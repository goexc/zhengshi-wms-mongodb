using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Plan;

public sealed record PlanStatusFilterOption(string Value, string Label);

public sealed class PlanRowVm
{
    public PlanRowVm(PlanItem item)
    {
        Item = item;
        IsCompleted = string.Equals(item.Status, PlanStatuses.Completed, StringComparison.Ordinal);
        IsPurchase = string.Equals(item.Type, PlanTypes.Purchase, StringComparison.Ordinal);
        QuantityText = string.IsNullOrWhiteSpace(item.MaterialUnit)
            ? item.MaterialQuantity.ToString("0.###", CultureInfo.InvariantCulture)
            : $"{item.MaterialQuantity.ToString("0.###", CultureInfo.InvariantCulture)} {item.MaterialUnit}";
        PartnerText = !string.IsNullOrWhiteSpace(item.SupplierName)
            ? $"供应商：{item.SupplierName}"
            : !string.IsNullOrWhiteSpace(item.CustomerName)
                ? $"客户：{item.CustomerName}"
                : "—";
        DeadlineText = BeijingTime.FormatDate(item.Deadline);
    }

    public PlanItem Item { get; }
    public string Id => Item.Id;
    public string Type => Item.Type;
    public string Status => Item.Status;
    public bool IsCompleted { get; }
    public bool CanMutate => !IsCompleted;
    public bool IsPurchase { get; }
    public string MaterialModel => string.IsNullOrWhiteSpace(Item.MaterialModel) ? "-" : Item.MaterialModel;
    public string MaterialName => Item.MaterialName;
    public string QuantityText { get; }
    public string PartnerText { get; }
    public string DeadlineText { get; }
}

public sealed partial class PlanListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _notify;
    private bool _initialized;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _selectedStatus = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 10;
    [ObservableProperty] private long _totalCount;

    public ObservableCollection<PlanRowVm> Items { get; } = [];

    public IReadOnlyList<PlanStatusFilterOption> StatusOptions { get; } =
    [
        new(string.Empty, "全部状态"),
        new(PlanStatuses.Running, "执行中"),
        new(PlanStatuses.Completed, "已完成"),
    ];

    public bool CanViewList { get; }
    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanChangeStatus { get; }
    public bool CanDelete { get; }

    public PlanListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _notify = notify;

        var buttons = session.Permissions.Buttons;
        CanViewList = PermissionChecker.CanViewPlanList(buttons)
            || PermissionChecker.HasMenu(session.NormalizedMenus, PermissionCodes.MenuPlan);
        CanAdd = PermissionChecker.CanAddPlan(buttons);
        CanEdit = PermissionChecker.CanEditPlan(buttons);
        CanChangeStatus = PermissionChecker.CanChangePlanStatus(buttons);
        CanDelete = PermissionChecker.CanDeletePlan(buttons);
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
        SelectedStatus = string.Empty;
        await LoadPageAsync(1);
    }

    public async Task LoadPageAsync(int page)
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var safePage = Math.Max(1, page);
            var safeSize = Math.Clamp(PageSize, 5, 50);
            var data = await _apiClient.GetPlansAsync(new PlanPageQuery
            {
                Page = safePage,
                Size = safeSize,
                Status = string.IsNullOrWhiteSpace(SelectedStatus) ? null : SelectedStatus
            });

            CurrentPage = safePage;
            PageSize = safeSize;
            TotalCount = data.Total;
            Items.Clear();
            foreach (var item in data.List)
            {
                Items.Add(new PlanRowVm(item));
            }
            _notify($"计划列表已加载：共 {TotalCount} 条（按截止日期升序）", false);
        }
        catch (Exception ex)
        {
            _notify($"加载计划失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (!CanAdd)
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有新增计划的权限。");
            return;
        }
        if (_dialogs.ShowPlanEditorDialog(editingPlan: null))
        {
            await LoadPageAsync(1);
        }
    }

    [RelayCommand]
    private async Task EditAsync(PlanRowVm? row)
    {
        if (!CanEdit || row is null || row.IsCompleted) return;
        if (_dialogs.ShowPlanEditorDialog(editingPlan: row.Item))
        {
            await LoadPageAsync(CurrentPage);
        }
    }

    [RelayCommand]
    private async Task MarkCompletedAsync(PlanRowVm? row)
    {
        if (!CanChangeStatus || row is null || row.IsCompleted) return;
        if (!_dialogs.Confirm(
            "确认标记计划已完成",
            $"确定将「{row.Type} · {row.MaterialName}（{row.MaterialModel}）」标记为已完成吗？\r\n注意：计划完成后不可逆，无法再次编辑、删除或恢复执行。",
            warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.UpdatePlanStatusAsync(row.Id, PlanStatuses.Completed);
            _notify($"计划「{row.MaterialName}」已标记完成", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("状态更新失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(PlanRowVm? row)
    {
        if (!CanDelete || row is null || row.IsCompleted) return;
        if (!_dialogs.Confirm("删除计划", $"确定删除「{row.Type} · {row.MaterialName}（{row.MaterialModel}）」吗？", warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.RemovePlanAsync(row.Id);
            _notify($"已删除计划「{row.MaterialName}」", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }
}
