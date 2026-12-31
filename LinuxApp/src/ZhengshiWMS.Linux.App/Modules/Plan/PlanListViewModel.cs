using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Plan;

public sealed class PlanRowVm
{
    public PlanItem Raw { get; }
    public PlanRowVm(PlanItem raw) => Raw = raw;
    public string Type => Raw.Type;
    public string PartnerName => !string.IsNullOrWhiteSpace(Raw.SupplierName) ? Raw.SupplierName : (!string.IsNullOrWhiteSpace(Raw.CustomerName) ? Raw.CustomerName : "—");
    public string MaterialModel => Raw.MaterialModel;
    public string MaterialName => Raw.MaterialName;
    public string QuantityText => $"{OutboundDomainHelper.FormatQty(Raw.MaterialQuantity)} {Raw.MaterialUnit}".Trim();
    public string DeadlineText => Raw.Deadline > 0 ? BeijingTime.FormatDate(Raw.Deadline) : "—";
    public string Status => Raw.Status;
    public bool IsRunning => string.Equals(Raw.Status, PlanStatuses.Running, StringComparison.Ordinal);
    public string ToggleStatusLabel => IsRunning ? "标为完成" : "恢复执行";
}

public sealed partial class PlanListViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private CancellationTokenSource? _loadCts;

    public ObservableCollection<PlanRowVm> Items { get; } = [];
    [ObservableProperty] private string _selectedStatus = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanChangeStatus { get; }
    public bool CanDelete { get; }

    public bool IsAll => string.IsNullOrEmpty(SelectedStatus);
    public bool IsRunningFilter => SelectedStatus == PlanStatuses.Running;
    public bool IsCompletedFilter => SelectedStatus == PlanStatuses.Completed;
    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 条计划 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;
    public bool IsEmpty => !IsLoading && Items.Count == 0;

    public PlanListViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;
        var btns = session.Permissions.Buttons;
        CanAdd = PermissionChecker.CanAddPlan(btns);
        CanEdit = PermissionChecker.CanEditPlan(btns);
        CanChangeStatus = PermissionChecker.CanChangePlanStatus(btns);
        CanDelete = PermissionChecker.CanDeletePlan(btns);
    }

    partial void OnSelectedStatusChanged(string value)
    {
        OnPropertyChanged(nameof(IsAll));
        OnPropertyChanged(nameof(IsRunningFilter));
        OnPropertyChanged(nameof(IsCompletedFilter));
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (Items.Count == 0) await LoadAsync();
    }

    public Task RefreshPageAsync() => LoadAsync();

    [RelayCommand] private async Task SelectStatusAsync(string? status) { SelectedStatus = status ?? string.Empty; CurrentPage = 1; await LoadAsync(); }
    [RelayCommand] private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private async Task AddNewAsync()
    {
        if (!CanAdd) return;
        if (await _dialogs.ShowPlanEditDialogAsync(null)) { _onNotify("计划已新增", false); await LoadAsync(); }
    }

    [RelayCommand]
    private async Task EditRowAsync(PlanRowVm? row)
    {
        if (row is null || !CanEdit) return;
        if (await _dialogs.ShowPlanEditDialogAsync(row.Raw)) { _onNotify("计划已更新", false); await LoadAsync(); }
    }

    [RelayCommand]
    private async Task ToggleStatusAsync(PlanRowVm? row)
    {
        if (row is null || !CanChangeStatus) return;
        var next = row.IsRunning ? PlanStatuses.Completed : PlanStatuses.Running;
        try
        {
            await _apiClient.UpdatePlanStatusAsync(row.Raw.Id, next);
            _onNotify($"计划状态已变更为「{next}」", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("状态变更失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task DeleteRowAsync(PlanRowVm? row)
    {
        if (row is null || !CanDelete) return;
        if (!await _dialogs.ConfirmAsync("删除计划", $"确定删除物料「{row.MaterialModel}」的计划记录吗？", warning: true)) return;
        try
        {
            await _apiClient.RemovePlanAsync(row.Raw.Id);
            _onNotify("计划已删除", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("删除失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand] private Task PrevPageAsync() { if (!CanPrevPage) return Task.CompletedTask; CurrentPage--; return LoadAsync(); }
    [RelayCommand] private Task NextPageAsync() { if (!CanNextPage) return Task.CompletedTask; CurrentPage++; return LoadAsync(); }

    private async Task LoadAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsLoading = true;
        try
        {
            var data = await _apiClient.GetPlansAsync(new PlanPageQuery
            {
                Page = CurrentPage, Size = 20, Status = string.IsNullOrEmpty(SelectedStatus) ? null : SelectedStatus
            }, ct);
            if (ct.IsCancellationRequested) return;
            Items.Clear();
            foreach (var p in data.List ?? []) Items.Add(new PlanRowVm(p));
            TotalCount = data.Total;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _onNotify($"加载计划失败：{ApiErrorFormatter.Format(ex)}", true); }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(TotalPages));
                OnPropertyChanged(nameof(PageSummary));
                OnPropertyChanged(nameof(CanPrevPage));
                OnPropertyChanged(nameof(CanNextPage));
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    public void Dispose() { _loadCts?.Cancel(); _loadCts?.Dispose(); }
}
