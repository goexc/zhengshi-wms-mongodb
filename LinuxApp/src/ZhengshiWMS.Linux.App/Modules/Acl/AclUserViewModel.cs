using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public sealed class AclUserRowVm
{
    public AclUserItem Raw { get; }
    public AclUserRowVm(AclUserItem raw) => Raw = raw;
    public string Name => Raw.Name;
    public string Mobile => Raw.Mobile;
    public string DepartmentName => string.IsNullOrWhiteSpace(Raw.DepartmentName) ? "—" : Raw.DepartmentName;
    public string RolesText => Raw.RolesName is { Count: > 0 } ? string.Join("、", Raw.RolesName) : "未分配";
    public string Status => Raw.Status;
    public bool IsEnabled => string.Equals(Raw.Status, AclStatuses.Enabled, StringComparison.Ordinal);
    public string ToggleLabel => IsEnabled ? "禁用" : "启用";
}

public sealed partial class AclUserViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private CancellationTokenSource? _loadCts;

    public ObservableCollection<AclUserRowVm> Users { get; } = [];
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterMobile = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 名用户 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;

    public AclUserViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;
    }

    public async Task OnNavigatedToAsync(NavigationRequest request) { if (Users.Count == 0) await LoadAsync(); }
    public Task RefreshPageAsync() => LoadAsync();

    [RelayCommand] private async Task QueryAsync() { CurrentPage = 1; await LoadAsync(); }
    [RelayCommand] private async Task AddNewAsync() { if (await _dialogs.ShowAclUserEditDialogAsync(null)) { _onNotify("已新增系统用户", false); await LoadAsync(); } }
    [RelayCommand] private async Task EditRowAsync(AclUserRowVm? row) { if (row is not null && await _dialogs.ShowAclUserEditDialogAsync(row.Raw)) { _onNotify($"用户「{row.Name}」已更新", false); await LoadAsync(); } }

    [RelayCommand]
    private async Task AssignRolesAsync(AclUserRowVm? row)
    {
        if (row is null) return;
        try
        {
            var allRoles = await _apiClient.GetRolesListAsync();
            var existing = (row.Raw.RolesId ?? []).ToHashSet(StringComparer.Ordinal);
            var opts = allRoles.Select(r => new AclCheckOptionVm(r.Id, r.Name, r.Status, 0, existing.Contains(r.Id))).ToList();
            if (await _dialogs.ShowAclCheckListDialogAsync($"分配角色 · {row.Name}", $"手机号：{row.Mobile}", opts,
                ids => _apiClient.UpdateUserRolesAsync(row.Raw.Id, ids)))
            {
                _onNotify($"已更新「{row.Name}」角色授权", false);
                await LoadAsync();
            }
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("加载角色失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task ResetPasswordAsync(AclUserRowVm? row)
    {
        if (row is null) return;
        var pwd = await _dialogs.PromptTextAsync($"重置密码 · {row.Name}", "请输入新登录密码（至少 6 位）：", "输入新密码", "确认重置", required: true);
        if (string.IsNullOrWhiteSpace(pwd)) return;
        try
        {
            await _apiClient.ResetUserPasswordAsync(row.Raw.Id, pwd.Trim());
            _onNotify($"已重置「{row.Name}」密码", false);
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("重置密码失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task ToggleStatusAsync(AclUserRowVm? row)
    {
        if (row is null) return;
        var next = row.IsEnabled ? AclStatuses.Disabled : AclStatuses.Enabled;
        try
        {
            await _apiClient.UpdateUsersStatusAsync([row.Raw.Id], next);
            _onNotify($"用户「{row.Name}」已{next}", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("变更状态失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task DeleteRowAsync(AclUserRowVm? row)
    {
        if (row is null) return;
        if (!await _dialogs.ConfirmAsync("删除用户", $"确定彻底删除用户「{row.Name}（{row.Mobile}）」吗？", warning: true)) return;
        try
        {
            await _apiClient.RemoveUserHardAsync(row.Raw.Id);
            _onNotify($"用户「{row.Name}」已删除", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("删除失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand] private Task PrevPageAsync() { if (!CanPrevPage) return Task.CompletedTask; CurrentPage--; return LoadAsync(); }
    [RelayCommand] private Task NextPageAsync() { if (!CanNextPage) return Task.CompletedTask; CurrentPage++; return LoadAsync(); }

    private async Task LoadAsync()
    {
        _loadCts?.Cancel(); _loadCts?.Dispose(); _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        IsLoading = true;
        try
        {
            var data = await _apiClient.GetUsersAsync(new AclUserPageQuery
            {
                Page = CurrentPage, Size = 20,
                Name = string.IsNullOrWhiteSpace(FilterName) ? null : FilterName.Trim(),
                Mobile = string.IsNullOrWhiteSpace(FilterMobile) ? null : FilterMobile.Trim()
            }, ct);
            if (ct.IsCancellationRequested) return;
            Users.Clear();
            foreach (var u in data.List ?? []) Users.Add(new AclUserRowVm(u));
            TotalCount = data.Total;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _onNotify($"加载用户失败：{ApiErrorFormatter.Format(ex)}", true); }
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
