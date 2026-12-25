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

public sealed class AclUserRowVm
{
    public AclUserRowVm(AclUserItem item)
    {
        Item = item;
        IsEnabled = string.Equals(item.Status, AclStatuses.Enabled, StringComparison.Ordinal);
        IsDeleted = string.Equals(item.Status, AclStatuses.Deleted, StringComparison.Ordinal);
        RolesText = item.RolesName is { Count: > 0 } ? string.Join("、", item.RolesName) : "—";
        ToggleStatusText = IsEnabled ? "禁用" : "启用";
        CreatedAtText = BeijingTime.FormatDateTime(item.CreatedAt);
        UpdatedAtText = BeijingTime.FormatDateTime(item.UpdatedAt);
    }

    public AclUserItem Item { get; }
    public string Id => Item.Id;
    public string Name => Item.Name;
    public string Sex => string.IsNullOrWhiteSpace(Item.Sex) ? "-" : Item.Sex;
    public string Mobile => Item.Mobile;
    public string Email => string.IsNullOrWhiteSpace(Item.Email) ? "—" : Item.Email;
    public string DepartmentName => string.IsNullOrWhiteSpace(Item.DepartmentName) ? "—" : Item.DepartmentName;
    public string RolesText { get; }
    public string Status => Item.Status;
    public bool IsEnabled { get; }
    public bool IsDeleted { get; }
    public bool CanMutate => !IsDeleted;
    public string ToggleStatusText { get; }
    public string Remark => string.IsNullOrWhiteSpace(Item.Remark) ? "—" : Item.Remark;
    public string CreatedAtText { get; }
    public string UpdatedAtText { get; }
}

public sealed partial class AclUserListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _notify;
    private bool _initialized;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterMobile = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private long _totalCount;

    public ObservableCollection<AclUserRowVm> Items { get; } = [];

    public AclUserListViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _notify = notify;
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
        FilterMobile = string.Empty;
        await LoadPageAsync(1);
    }

    public async Task LoadPageAsync(int page)
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var safePage = Math.Max(1, page);
            var data = await _apiClient.GetUsersAsync(new AclUserPageQuery
            {
                Page = safePage,
                Size = Math.Clamp(PageSize, 5, 100),
                Name = string.IsNullOrWhiteSpace(FilterName) ? null : FilterName.Trim(),
                Mobile = string.IsNullOrWhiteSpace(FilterMobile) ? null : FilterMobile.Trim()
            });

            CurrentPage = safePage;
            TotalCount = data.Total;
            Items.Clear();
            foreach (var u in data.List)
            {
                Items.Add(new AclUserRowVm(u));
            }
            _notify($"用户列表已加载：共 {TotalCount} 人", false);
        }
        catch (Exception ex)
        {
            _notify($"加载用户列表失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (_dialogs.ShowAclUserEditorDialog(editingUser: null))
        {
            await LoadPageAsync(1);
        }
    }

    [RelayCommand]
    private async Task EditAsync(AclUserRowVm? row)
    {
        if (row is null || !row.CanMutate) return;
        if (_dialogs.ShowAclUserEditorDialog(editingUser: row.Item))
        {
            await LoadPageAsync(CurrentPage);
        }
    }

    [RelayCommand]
    private async Task AssignRolesAsync(AclUserRowVm? row)
    {
        if (row is null || !row.CanMutate) return;
        if (_dialogs.ShowAclUserRolesDialog(row.Item))
        {
            await LoadPageAsync(CurrentPage);
        }
    }

    [RelayCommand]
    private async Task ResetPasswordAsync(AclUserRowVm? row)
    {
        if (row is null || !row.CanMutate) return;
        var pwd = _dialogs.PromptText(
            $"重置密码 · {row.Name}",
            $"请输入「{row.Name}（{row.Mobile}）」的新密码（至少 6 位，不含首尾空格）：\r\n重置成功后服务端将强制该账号下线重新登录。",
            placeholder: "请输入新密码（≥ 6 位）",
            confirmButtonText: "确认重置",
            required: true,
            requiredMessage: "新密码不能为空",
            maxLength: 64,
            initialValue: null,
            isPassword: true,
            trimResult: false);
        if (pwd is null) return;
        if (pwd.Length < 6 || pwd != pwd.Trim())
        {
            _dialogs.ShowWarning("密码格式无效", "新密码至少 6 位，且不能包含首尾空格。");
            return;
        }
        try
        {
            await _apiClient.ResetUserPasswordAsync(row.Id, pwd);
            _notify($"已重置「{row.Name}」的登录密码", false);
            _dialogs.ShowInfo("重置成功", $"用户「{row.Name}」密码已重置，旧会话令牌已立即失效。");
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("重置密码失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task ToggleStatusAsync(AclUserRowVm? row)
    {
        if (row is null || !row.CanMutate) return;
        var nextStatus = row.IsEnabled ? AclStatuses.Disabled : AclStatuses.Enabled;
        if (!_dialogs.Confirm(
            $"{row.ToggleStatusText}用户",
            $"确定将用户「{row.Name}（{row.Mobile}）」状态变更为「{nextStatus}」吗？",
            warning: row.IsEnabled))
        {
            return;
        }
        try
        {
            await _apiClient.UpdateUsersStatusAsync([row.Id], nextStatus);
            _notify($"用户「{row.Name}」已{row.ToggleStatusText}", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("变更状态失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(AclUserRowVm? row)
    {
        if (row is null || !row.CanMutate) return;
        if (!_dialogs.Confirm(
            "删除用户",
            $"确定删除用户「{row.Name}（{row.Mobile}）」吗？\r\n删除将执行软删、清空其角色策略并强制踢下线（系统根账号及当前登录账号不可删除）。",
            warning: true))
        {
            return;
        }
        try
        {
            // 与 Web 一致：通过 PATCH /user/status (status="删除") 执行软删
            await _apiClient.UpdateUsersStatusAsync([row.Id], AclStatuses.Deleted);
            _notify($"已删除用户「{row.Name}」", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }
}
