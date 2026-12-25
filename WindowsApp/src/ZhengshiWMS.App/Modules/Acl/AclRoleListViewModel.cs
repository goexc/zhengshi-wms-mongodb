using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public sealed class AclRoleRowVm
{
    public AclRoleRowVm(AclRoleItem item, bool canDelete = true)
    {
        Item = item;
        IsEnabled = string.Equals(item.Status, AclStatuses.Enabled, StringComparison.Ordinal);
        IsDeleted = string.Equals(item.Status, AclStatuses.Deleted, StringComparison.Ordinal);
        CanDeleteRow = canDelete && IsEnabled;
        ToggleStatusText = IsEnabled ? "禁用" : "启用";
        CreatedAtText = BeijingTime.FormatDateTime(item.CreatedAt);
        UpdatedAtText = BeijingTime.FormatDateTime(item.UpdatedAt);
    }

    public AclRoleItem Item { get; }
    public string Id => Item.Id;
    public string Name => Item.Name;
    public string Status => Item.Status;
    public bool IsEnabled { get; }
    public bool IsDeleted { get; }
    public bool CanMutate => !IsDeleted;
    public bool CanDeleteRow { get; }
    public string ToggleStatusText { get; }
    public string Remark => string.IsNullOrWhiteSpace(Item.Remark) ? "—" : Item.Remark;
    public string CreatedAtText { get; }
    public string UpdatedAtText { get; }
}

public sealed partial class AclRoleListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _notify;
    private bool _initialized;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private long _totalCount;

    public ObservableCollection<AclRoleRowVm> Items { get; } = [];

    public bool CanFilterList { get; }
    public bool CanDelete { get; }

    public AclRoleListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _notify = notify;

        var buttons = session.Permissions.Buttons;
        CanFilterList = PermissionChecker.CanViewRoleList(buttons)
            || PermissionChecker.HasMenu(session.NormalizedMenus, RoutePaths.AclRole);
        CanDelete = PermissionChecker.CanDeleteRole(buttons);
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_initialized)
        {
            _initialized = true;
            await LoadPageAsync(1);
        }
    }

    public Task RefreshPageAsync() => LoadPageAsync(CurrentPage);

    [RelayCommand]
    public Task QueryAsync() => LoadPageAsync(1);

    [RelayCommand]
    private async Task ResetAsync()
    {
        FilterName = string.Empty;
        await LoadPageAsync(1);
    }

    public async Task LoadPageAsync(int page)
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var safePage = Math.Max(1, page);
            var data = await _apiClient.GetRolesPageAsync(new AclRolePageQuery
            {
                Page = safePage,
                Size = Math.Clamp(PageSize, 1, 100),
                Name = string.IsNullOrWhiteSpace(FilterName) ? null : FilterName.Trim()
            });

            CurrentPage = safePage;
            TotalCount = data.Total;
            Items.Clear();
            foreach (var r in data.List)
            {
                Items.Add(new AclRoleRowVm(r, CanDelete));
            }
            _notify($"角色列表已加载：共 {TotalCount} 条", false);
        }
        catch (Exception ex)
        {
            _notify($"加载角色列表失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (_dialogs.ShowAclRoleEditorDialog(editingRole: null))
        {
            await LoadPageAsync(1);
        }
    }

    [RelayCommand]
    private async Task EditAsync(AclRoleRowVm? row)
    {
        if (row is null || !row.CanMutate) return;
        if (_dialogs.ShowAclRoleEditorDialog(editingRole: row.Item))
        {
            await LoadPageAsync(CurrentPage);
        }
    }

    [RelayCommand]
    private void AssignMenus(AclRoleRowVm? row)
    {
        if (row is null || !row.CanMutate) return;
        if (_dialogs.ShowRoleMenuAssignDialog(row.Item))
        {
            _notify($"已更新角色「{row.Name}」的菜单与按钮权限", false);
        }
    }

    [RelayCommand]
    private void AssignApis(AclRoleRowVm? row)
    {
        if (row is null || !row.CanMutate) return;
        if (_dialogs.ShowRoleApiAssignDialog(row.Item))
        {
            _notify($"已更新角色「{row.Name}」的后端 API 访问策略", false);
        }
    }

    [RelayCommand]
    private async Task ToggleStatusAsync(AclRoleRowVm? row)
    {
        if (row is null || !row.CanMutate) return;
        var nextStatus = row.IsEnabled ? AclStatuses.Disabled : AclStatuses.Enabled;
        if (!_dialogs.Confirm(
            $"{row.ToggleStatusText}角色",
            $"确定将角色「{row.Name}」状态变更为「{nextStatus}」吗？（系统超级管理员角色不可禁用）",
            warning: row.IsEnabled))
        {
            return;
        }
        try
        {
            await _apiClient.UpdateRolesStatusAsync([row.Id], nextStatus);
            _notify($"角色「{row.Name}」已{row.ToggleStatusText}", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("变更状态失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(AclRoleRowVm? row)
    {
        if (!CanDelete || row is null || !row.CanDeleteRow) return;
        if (!_dialogs.Confirm(
            "删除角色",
            $"确定删除角色「{row.Name}」吗？\r\n删除将执行软删并清空该角色绑定的菜单与 Casbin 策略（超级管理员角色不可删除）。",
            warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.UpdateRolesStatusAsync([row.Id], AclStatuses.Deleted);
            _notify($"已删除角色「{row.Name}」", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }
}
