using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public sealed class AclRoleRowVm
{
    public AclRoleItem Raw { get; }
    public AclRoleRowVm(AclRoleItem raw) => Raw = raw;
    public string Name => Raw.Name;
    public string Remark => string.IsNullOrWhiteSpace(Raw.Remark) ? "—" : Raw.Remark;
    public string Status => Raw.Status;
    public bool IsEnabled => string.Equals(Raw.Status, AclStatuses.Enabled, StringComparison.Ordinal);
    public string ToggleLabel => IsEnabled ? "禁用" : "启用";
}

public sealed partial class AclRoleViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private CancellationTokenSource? _loadCts;

    public ObservableCollection<AclRoleRowVm> Roles { get; } = [];
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;

    public bool CanDelete { get; }
    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 个角色 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;

    public AclRoleViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;
        CanDelete = PermissionChecker.CanDeleteRole(session.Permissions.Buttons);
    }

    public async Task OnNavigatedToAsync(NavigationRequest request) { if (Roles.Count == 0) await LoadAsync(); }
    public Task RefreshPageAsync() => LoadAsync();

    [RelayCommand] private async Task QueryAsync() { CurrentPage = 1; await LoadAsync(); }

    [RelayCommand]
    private async Task AddNewAsync()
    {
        var name = await _dialogs.PromptTextAsync("新增角色", "请输入角色名称：", "如 财务审核员", "创建角色", required: true);
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            await _apiClient.AddRoleAsync(new AclRoleSaveRequest { Name = name.Trim(), Status = AclStatuses.Enabled });
            _onNotify($"已新增角色「{name.Trim()}」", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("新增角色失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task EditRowAsync(AclRoleRowVm? row)
    {
        if (row is null) return;
        var name = await _dialogs.PromptTextAsync($"重命名角色 · {row.Name}", "请输入新的角色名称：", row.Name, "保存修改", required: true, initialValue: row.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            await _apiClient.UpdateRoleAsync(new AclRoleSaveRequest
            {
                Id = row.Raw.Id,
                ParentId = row.Raw.ParentId,
                Name = name.Trim(),
                Status = row.Raw.Status,
                Remark = row.Raw.Remark
            });
            _onNotify("角色已更新", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("更新角色失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task AssignMenusAsync(AclRoleRowVm? row)
    {
        if (row is null) return;
        try
        {
            var allTask = _apiClient.GetAllMenusAsync();
            var assignedTask = _apiClient.GetRoleMenusAsync(row.Raw.Id);
            await Task.WhenAll(allTask, assignedTask);
            var set = (await assignedTask).ToHashSet(StringComparer.Ordinal);
            var opts = new List<AclCheckOptionVm>();
            FlattenMenus(await allTask, 0, set, opts);
            if (await _dialogs.ShowAclCheckListDialogAsync($"分配菜单与按钮权限 · {row.Name}", "勾选该角色允许访问的页面与按钮权限", opts,
                ids => _apiClient.AssignRoleMenusAsync(row.Raw.Id, ids)))
            {
                _onNotify($"角色「{row.Name}」菜单权限已保存", false);
            }
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("加载菜单权限失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task AssignApisAsync(AclRoleRowVm? row)
    {
        if (row is null) return;
        try
        {
            var allTask = _apiClient.GetAllApisAsync();
            var assignedTask = _apiClient.GetRoleApisAsync(row.Raw.Id);
            await Task.WhenAll(allTask, assignedTask);
            var set = (await assignedTask).ToHashSet(StringComparer.Ordinal);
            var opts = new List<AclCheckOptionVm>();
            FlattenApis(await allTask, 0, set, opts);
            if (await _dialogs.ShowAclCheckListDialogAsync($"分配后端接口权限 · {row.Name}", "勾选该角色允许调用的 Casbin REST API 接口", opts,
                ids => _apiClient.AssignRoleApisAsync(row.Raw.Id, ids)))
            {
                _onNotify($"角色「{row.Name}」接口权限已保存", false);
            }
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("加载接口权限失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task ToggleStatusAsync(AclRoleRowVm? row)
    {
        if (row is null) return;
        var next = row.IsEnabled ? AclStatuses.Disabled : AclStatuses.Enabled;
        try
        {
            await _apiClient.UpdateRolesStatusAsync([row.Raw.Id], next);
            _onNotify($"角色「{row.Name}」已{next}", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("变更状态失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task DeleteRowAsync(AclRoleRowVm? row)
    {
        if (row is null || !CanDelete) return;
        if (!await _dialogs.ConfirmAsync("删除角色", $"确定彻底删除角色「{row.Name}」吗？", warning: true)) return;
        try
        {
            await _apiClient.RemoveRoleHardAsync(row.Raw.Id);
            _onNotify($"角色「{row.Name}」已删除", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("删除失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand] private Task PrevPageAsync() { if (!CanPrevPage) return Task.CompletedTask; CurrentPage--; return LoadAsync(); }
    [RelayCommand] private Task NextPageAsync() { if (!CanNextPage) return Task.CompletedTask; CurrentPage++; return LoadAsync(); }

    private static void FlattenMenus(IEnumerable<MenuNode> nodes, int depth, HashSet<string> selected, List<AclCheckOptionVm> target)
    {
        foreach (var n in nodes)
        {
            var title = !string.IsNullOrWhiteSpace(n.Meta?.Title) ? n.Meta.Title : n.Name;
            var sub = !string.IsNullOrWhiteSpace(n.Meta?.Perms) ? n.Meta.Perms : n.Path;
            target.Add(new AclCheckOptionVm(n.Id, title, sub ?? string.Empty, depth, selected.Contains(n.Id)));
            if (n.Children is { Count: > 0 }) FlattenMenus(n.Children, depth + 1, selected, target);
        }
    }

    private static void FlattenApis(IEnumerable<AclApiItem> nodes, int depth, HashSet<string> selected, List<AclCheckOptionVm> target)
    {
        foreach (var n in nodes)
        {
            var sub = string.IsNullOrWhiteSpace(n.Uri) ? "分组" : $"{n.Method} {n.Uri}";
            target.Add(new AclCheckOptionVm(n.Id, n.Name, sub, depth, selected.Contains(n.Id)));
            if (n.Children is { Count: > 0 }) FlattenApis(n.Children, depth + 1, selected, target);
        }
    }

    private async Task LoadAsync()
    {
        _loadCts?.Cancel(); _loadCts?.Dispose(); _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        IsLoading = true;
        try
        {
            var data = await _apiClient.GetRolesPageAsync(new AclRolePageQuery { Page = CurrentPage, Size = 20, Name = string.IsNullOrWhiteSpace(FilterName) ? null : FilterName.Trim() }, ct);
            if (ct.IsCancellationRequested) return;
            Roles.Clear();
            foreach (var r in data.List ?? []) Roles.Add(new AclRoleRowVm(r));
            TotalCount = data.Total;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _onNotify($"加载角色失败：{ApiErrorFormatter.Format(ex)}", true); }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(TotalPages));
                OnPropertyChanged(nameof(PageSummary));
                OnPropertyChanged(nameof(CanPrevPage));
                OnPropertyChanged(nameof(CanNextPage));
            }
        }
    }

    public void Dispose() { _loadCts?.Cancel(); _loadCts?.Dispose(); }
}
