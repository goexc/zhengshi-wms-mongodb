using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

public enum InboundQueueTab
{
    All = 0,
    PendingFinance = 1,
    Approved = 2
}

public sealed record InboundPriceStatusOption(string Label, string Value);

public sealed class InboundReceiptRowVm
{
    public InboundReceiptItem Item { get; }
    public bool CanViewPrice { get; }

    public string Id => Item.Id;
    public string Code => Item.Code;
    public string Type => Item.Type;
    public string Status => Item.Status;
    public string PartnerName => Item.PartnerDisplayName;
    public string OperatingEntityName => Item.OperatingEntityDisplayName;
    public string ReceivingDateText => BeijingTime.FormatDate(Item.ReceivingDate);
    public string FinanceBadgeText => InboundDomainHelper.StatusBadgeText(Item, CanViewPrice);
    public string AmountText => CanViewPrice ? OutboundDomainHelper.FormatMoney3(Item.TotalAmount) : "—";
    public string TaxableAmountText => CanViewPrice ? OutboundDomainHelper.FormatMoney3(Item.TaxableAmount) : "—";
    public string ProgressBadge => InboundDomainHelper.BuildProgressSummary(Item, CanViewPrice);

    public InboundReceiptRowVm(InboundReceiptItem item, bool canViewPrice)
    {
        Item = item;
        CanViewPrice = canViewPrice;
    }
}

public sealed class InboundMaterialDisplayRow
{
    public int Index { get; }
    public string Model { get; }
    public string Name { get; }
    public string Specification { get; }
    public string QuantityText { get; }
    public string Unit { get; }
    public string PriceText { get; }
    public string TaxModeText { get; }
    public string SubtotalText { get; }

    public InboundMaterialDisplayRow(InboundMaterialItem item, bool canViewPrice)
    {
        var qty = item.EffectiveQuantity;
        Index = item.Index;
        Model = item.Model;
        Name = item.Name;
        Specification = item.Specification;
        QuantityText = OutboundDomainHelper.FormatQty(qty);
        Unit = item.Unit;
        PriceText = canViewPrice ? OutboundDomainHelper.FormatPrecisionMoney(item.Price) : string.Empty;
        TaxModeText = canViewPrice ? TaxModes.Label(item.TaxMode) : string.Empty;
        SubtotalText = canViewPrice ? OutboundDomainHelper.FormatMoney3(qty * item.Price) : string.Empty;
    }
}

/// <summary>
/// 入库单管理页（/inbound/receipt）ViewModel（1:1 对齐 web/src/views/inbound/receipt/index.vue）。
/// 严格执行价格权限隔离：无价格权限的仓管人员列表、详情、历史批次均不可见单价与金额。
/// </summary>
public sealed partial class InboundListViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService? _clipboard;
    private readonly Action<string, bool> _onNotify;

    private CancellationTokenSource? _loadCts;
    private int _listSeq;
    private bool _initialized;

    public bool CanViewPrice { get; }
    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanFastAdd { get; }
    public bool CanFinanceApprove { get; }
    public bool CanReviseOrCorrect { get; }
    public bool CanLock { get; }
    public bool CanDelete { get; }
    public bool CanViewRecord { get; }

    public ObservableCollection<InboundReceiptRowVm> Receipts { get; } = [];
    public ObservableCollection<InboundMaterialDisplayRow> SelectedMaterials { get; } = [];
    public ObservableCollection<SupplierItem> SupplierFilterOptions { get; } = [];
    public ObservableCollection<CustomerItem> CustomerFilterOptions { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityFilterOptions { get; } = [];

    public IReadOnlyList<string> TypeOptions { get; } =
        ["全部", InboundTypes.Purchase, InboundTypes.Outsourcing, InboundTypes.Return, InboundTypes.Production];

    public IReadOnlyList<InboundPriceStatusOption> PriceStatusOptions { get; } =
    [
        new("全部", ""),
        new("含未定价物料", "has_unpriced"),
        new("已全部定价", "fully_priced")
    ];

    public IReadOnlyList<int> PageSizeOptions { get; } = [10, 20, 30, 50];

    [ObservableProperty] private InboundQueueTab _activeTab = InboundQueueTab.All;
    [ObservableProperty] private long _pendingFinanceCount;
    [ObservableProperty] private bool _isAdvancedFilterOpen;
    [ObservableProperty] private string _scanCode = string.Empty;
    [ObservableProperty] private string _filterCode = string.Empty;
    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _selectedType = "全部";
    [ObservableProperty] private InboundPriceStatusOption _selectedPriceStatus;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private DateTime? _startDate;
    [ObservableProperty] private DateTime? _endDate;
    [ObservableProperty] private int _page = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private long _total;
    [ObservableProperty] private string _jumpPageText = "1";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private InboundReceiptRowVm? _selectedRow;

    public bool IsTabAll => ActiveTab == InboundQueueTab.All;
    public bool IsTabPendingFinance => ActiveTab == InboundQueueTab.PendingFinance;
    public bool IsTabApproved => ActiveTab == InboundQueueTab.Approved;
    public string PendingFinanceTabLabel => PendingFinanceCount > 0 ? $"待财务核价 ({PendingFinanceCount})" : "待财务核价";
    public bool ShowPriceStatusFilter => CanViewPrice && !IsTabPendingFinance;
    public string FilterToggleText => IsAdvancedFilterOpen ? "收起筛选" : "更多筛选";

    public int TotalPages => Math.Max(1, (int)((Total + PageSize - 1) / PageSize));
    public string PageSummary => $"第 {Page} / {TotalPages} 页";
    public string SummaryText => IsLoading
        ? "正在加载入库单列表……"
        : $"共 {Total} 张入库单（当前页 {Receipts.Count} 张）";

    private InboundReceiptItem? Current => SelectedRow?.Item;
    public bool HasSelectedReceipt => Current is not null;

    // 精确互斥按钮状态（1:1 对齐 web/src/views/inbound/receipt/index.vue）
    public bool ShowEditButton => CanEdit && Current is not null && InboundDomainHelper.IsPendingFinance(Current) && !InboundDomainHelper.IsLocked(Current);
    public bool ShowFinanceApproveButton => CanFinanceApprove && Current is not null && InboundDomainHelper.IsPendingFinance(Current) && !InboundDomainHelper.IsLegacyProduction(Current);
    public bool ShowReviseButton => CanReviseOrCorrect && Current is not null && !InboundDomainHelper.IsPendingFinance(Current) && !InboundDomainHelper.IsLegacyProduction(Current) && !InboundDomainHelper.IsLocked(Current);
    public bool ShowCorrectButton => CanReviseOrCorrect && Current is not null && !InboundDomainHelper.IsPendingFinance(Current) && !InboundDomainHelper.IsLegacyProduction(Current) && !Current.HasLegacyRecords && !InboundDomainHelper.IsLocked(Current);
    public bool ShowLockButton => CanLock && Current is not null && !InboundDomainHelper.IsLocked(Current);
    public bool ShowUnlockButton => CanLock && Current is not null && InboundDomainHelper.IsLocked(Current);
    public bool ShowRecordButton => CanViewRecord && Current is { HasLegacyRecords: true };
    public bool ShowDeleteButton => CanDelete && Current is not null && !InboundDomainHelper.IsLocked(Current) && !Current.HasLegacyRecords;
    public bool CanQrOrCopy => Current is not null && !string.IsNullOrWhiteSpace(Current.Code);
    public bool CanViewAttachments => Current is { Annex.Count: > 0 };

    public string SelectedMetaSummary
    {
        get
        {
            var r = Current;
            if (r is null) return string.Empty;
            var parts = new List<string>
            {
                $"单号：{r.Code}",
                $"{(InboundDomainHelper.IsReturnType(r.Type) ? "退货客户" : "供应商")}：{r.PartnerDisplayName}",
                $"主体：{r.OperatingEntityDisplayName}",
                $"入库日：{BeijingTime.FormatDate(r.ReceivingDate)}",
                $"数量合计：{OutboundDomainHelper.FormatQty(InboundDomainHelper.SumQuantity(r.Materials))}"
            };
            if (CanViewPrice)
            {
                parts.Add($"总金额：¥{OutboundDomainHelper.FormatMoney3(r.TotalAmount)}");
                parts.Add($"入票池：¥{OutboundDomainHelper.FormatMoney3(r.TaxableAmount)}");
                if (!string.IsNullOrWhiteSpace(r.CarrierName)) parts.Add($"承运商：{r.CarrierName}");
                if (r.CarrierCost > 0m) parts.Add($"运费：¥{OutboundDomainHelper.FormatMoney3(r.CarrierCost)}");
                if (r.OtherCost > 0m) parts.Add($"杂费：¥{OutboundDomainHelper.FormatMoney3(r.OtherCost)}");
            }
            if (!string.IsNullOrWhiteSpace(r.RejectReason))
            {
                parts.Add($"⚠ 退回原因：{r.RejectReason}");
            }
            if (r.IsLocked)
            {
                parts.Add($"🔒 {OutboundDomainHelper.FormatLockFlagsSummary(r.LockFlags)}");
            }
            if (!string.IsNullOrWhiteSpace(r.Remark))
            {
                parts.Add($"备注：{r.Remark}");
            }
            return string.Join("   ｜   ", parts);
        }
    }

    public InboundListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> onNotify,
        IClipboardService? clipboard = null)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;
        _clipboard = clipboard;

        var buttons = session.Permissions.Buttons;
        CanViewPrice = PermissionChecker.CanViewInboundPrice(buttons);
        CanAdd = PermissionChecker.CanAddInbound(buttons);
        CanEdit = PermissionChecker.CanEditInbound(buttons);
        CanFastAdd = PermissionChecker.CanFastInbound(buttons);
        CanFinanceApprove = PermissionChecker.CanFinanceApproveInbound(buttons);
        CanReviseOrCorrect = PermissionChecker.CanReviseOrCorrectInbound(buttons);
        CanLock = PermissionChecker.CanLockInbound(buttons);
        CanDelete = PermissionChecker.CanDeleteInbound(buttons);
        CanViewRecord = PermissionChecker.CanViewInboundRecord(buttons);

        _selectedPriceStatus = PriceStatusOptions[0];
    }

    public Task OnNavigatedToAsync(NavigationRequest request) => EnsureInitializedAsync();

    public Task RefreshPageAsync() => LoadPageAsync();

    public async Task EnsureInitializedAsync()
    {
        if (!_initialized)
        {
            _initialized = true;
            await LoadFilterOptionsAsync();
        }
        await LoadPageAsync();
    }

    private async Task LoadFilterOptionsAsync()
    {
        try
        {
            var supTask = _apiClient.GetSuppliersAsync();
            var cusTask = _apiClient.GetCustomersAsync();
            var entTask = _apiClient.GetOperatingEntityOptionsAsync("all");
            await Task.WhenAll(supTask, cusTask, entTask);

            SupplierFilterOptions.Clear();
            SupplierFilterOptions.Add(new SupplierItem { Id = string.Empty, Name = "全部供应商" });
            foreach (var s in await supTask) SupplierFilterOptions.Add(s);
            SelectedSupplier = SupplierFilterOptions[0];

            CustomerFilterOptions.Clear();
            CustomerFilterOptions.Add(new CustomerItem { Id = string.Empty, Name = "全部客户" });
            foreach (var c in await cusTask) CustomerFilterOptions.Add(c);
            SelectedCustomer = CustomerFilterOptions[0];

            OperatingEntityFilterOptions.Clear();
            OperatingEntityFilterOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部经营主体", ShortName = "全部经营主体" });
            foreach (var e in await entTask) OperatingEntityFilterOptions.Add(e);
            SelectedOperatingEntity = OperatingEntityFilterOptions[0];
        }
        catch
        {
            // 筛选选项加载失败不阻断列表查询
        }
    }

    partial void OnActiveTabChanged(InboundQueueTab value)
    {
        OnPropertyChanged(nameof(IsTabAll));
        OnPropertyChanged(nameof(IsTabPendingFinance));
        OnPropertyChanged(nameof(IsTabApproved));
        OnPropertyChanged(nameof(ShowPriceStatusFilter));
    }

    partial void OnPendingFinanceCountChanged(long value)
        => OnPropertyChanged(nameof(PendingFinanceTabLabel));

    partial void OnIsAdvancedFilterOpenChanged(bool value)
        => OnPropertyChanged(nameof(FilterToggleText));

    partial void OnPageSizeChanged(int value)
    {
        if (!_initialized) return;
        Page = 1;
        _ = LoadPageAsync();
    }

    partial void OnSelectedRowChanged(InboundReceiptRowVm? value)
    {
        RebuildSelectedMaterials();
        NotifySelectionState();
    }

    private void RebuildSelectedMaterials()
    {
        SelectedMaterials.Clear();
        if (Current is null) return;
        foreach (var m in InboundDomainHelper.SortedMaterials(Current))
        {
            SelectedMaterials.Add(new InboundMaterialDisplayRow(m, CanViewPrice));
        }
    }

    private void NotifySelectionState()
    {
        OnPropertyChanged(nameof(HasSelectedReceipt));
        OnPropertyChanged(nameof(ShowEditButton));
        OnPropertyChanged(nameof(ShowFinanceApproveButton));
        OnPropertyChanged(nameof(ShowReviseButton));
        OnPropertyChanged(nameof(ShowCorrectButton));
        OnPropertyChanged(nameof(ShowLockButton));
        OnPropertyChanged(nameof(ShowUnlockButton));
        OnPropertyChanged(nameof(ShowRecordButton));
        OnPropertyChanged(nameof(ShowDeleteButton));
        OnPropertyChanged(nameof(CanQrOrCopy));
        OnPropertyChanged(nameof(CanViewAttachments));
        OnPropertyChanged(nameof(SelectedMetaSummary));
    }

    [RelayCommand]
    private async Task SwitchTabAsync(string? tabParam)
    {
        if (!int.TryParse(tabParam, out var idx)) return;
        ActiveTab = (InboundQueueTab)idx;
        ResetFilterValues();
        await LoadPageAsync();
    }

    [RelayCommand]
    private void ToggleAdvancedFilter() => IsAdvancedFilterOpen = !IsAdvancedFilterOpen;

    [RelayCommand]
    private async Task ScanLookupAsync()
    {
        var code = ScanCode?.Trim() ?? string.Empty;
        FilterCode = code;
        if (!string.IsNullOrEmpty(code))
        {
            ActiveTab = InboundQueueTab.All;
        }
        Page = 1;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task QueryAsync()
    {
        Page = 1;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task ResetFiltersAsync()
    {
        ScanCode = string.Empty;
        ResetFilterValues();
        await LoadPageAsync();
    }

    private void ResetFilterValues()
    {
        FilterCode = string.Empty;
        FilterModel = string.Empty;
        SelectedType = "全部";
        SelectedPriceStatus = PriceStatusOptions[0];
        SelectedSupplier = SupplierFilterOptions.FirstOrDefault();
        SelectedCustomer = CustomerFilterOptions.FirstOrDefault();
        SelectedOperatingEntity = OperatingEntityFilterOptions.FirstOrDefault();
        StartDate = null;
        EndDate = null;
        Page = 1;
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (Page <= 1 || IsLoading) return;
        Page--;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (Page >= TotalPages || IsLoading) return;
        Page++;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task JumpToPageAsync()
    {
        if (IsLoading) return;
        if (!int.TryParse(JumpPageText?.Trim(), out var target)) return;
        Page = Math.Clamp(target, 1, TotalPages);
        await LoadPageAsync();
    }

    public async Task LoadPageAsync()
    {
        var startStr = StartDate.HasValue ? BeijingTime.FormatDate(StartDate.Value) : string.Empty;
        var endStr = EndDate.HasValue ? BeijingTime.FormatDate(EndDate.Value) : string.Empty;
        if (!string.IsNullOrEmpty(startStr) && !string.IsNullOrEmpty(endStr) && string.CompareOrdinal(startStr, endStr) > 0)
        {
            _dialogs.ShowWarning("日期无效", "入库开始日期不能晚于入库结束日期。");
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        var seq = ++_listSeq;

        IsLoading = true;
        OnPropertyChanged(nameof(SummaryText));
        var prevSelectedId = SelectedRow?.Id;

        try
        {
            var query = new InboundReceiptsQuery
            {
                Page = Page,
                Size = PageSize,
                Code = string.IsNullOrWhiteSpace(FilterCode) ? null : FilterCode.Trim(),
                Model = string.IsNullOrWhiteSpace(FilterModel) ? null : FilterModel.Trim(),
                Type = SelectedType == "全部" ? null : SelectedType,
                FinanceStatus = ActiveTab switch
                {
                    InboundQueueTab.PendingFinance => InboundFinanceStatuses.PendingReview,
                    InboundQueueTab.Approved => InboundFinanceStatuses.Approved,
                    _ => null
                },
                PendingFinance = ActiveTab == InboundQueueTab.PendingFinance ? 1 : 0,
                PriceStatus = ShowPriceStatusFilter ? SelectedPriceStatus?.Value : null,
                SupplierId = string.IsNullOrWhiteSpace(SelectedSupplier?.Id) ? null : SelectedSupplier.Id,
                CustomerId = string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? null : SelectedCustomer.Id,
                OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                StartTime = string.IsNullOrEmpty(startStr) ? null : startStr,
                EndTime = string.IsNullOrEmpty(endStr) ? null : endStr
            };

            var result = await _apiClient.GetInboundReceiptsAsync(query, ct);
            if (seq != _listSeq || ct.IsCancellationRequested) return;

            Total = result.Total;
            JumpPageText = Page.ToString();
            Receipts.Clear();
            foreach (var item in result.List)
            {
                Receipts.Add(new InboundReceiptRowVm(item, CanViewPrice));
            }

            SelectedRow = !string.IsNullOrEmpty(prevSelectedId)
                ? Receipts.FirstOrDefault(r => string.Equals(r.Id, prevSelectedId, StringComparison.Ordinal)) ?? Receipts.FirstOrDefault()
                : Receipts.FirstOrDefault();

            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(PageSummary));
            OnPropertyChanged(nameof(SummaryText));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (seq == _listSeq)
            {
                var msg = $"加载入库单列表失败：{ApiErrorFormatter.Format(ex)}";
                _onNotify(msg, true);
            }
        }
        finally
        {
            if (seq == _listSeq)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(SummaryText));
            }
        }

        _ = RefreshPendingBadgeAsync();
    }

    private async Task RefreshPendingBadgeAsync()
    {
        try
        {
            var res = await _apiClient.GetInboundReceiptsAsync(new InboundReceiptsQuery
            {
                Page = 1,
                Size = 5,
                PendingFinance = 1
            });
            PendingFinanceCount = res.Total;
        }
        catch
        {
            // ignore badge refresh error
        }
    }

    // ─── 业务操作命令 ───

    [RelayCommand]
    public async Task OpenQuickAddAsync()
    {
        if (!CanAdd)
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有仓库一步入库权限。");
            return;
        }
        if (_dialogs.ShowInboundQuickDialog(null, out var code))
        {
            _onNotify(string.IsNullOrWhiteSpace(code) ? "入库单登记成功，已进入待财务核价队列" : $"入库单 {code} 登记成功，已进入待财务核价队列", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public async Task OpenFastAddAsync()
    {
        if (!CanFastAdd)
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有财务一步带价录单权限。");
            return;
        }
        if (_dialogs.ShowInboundFastDialog(out var code))
        {
            _onNotify(string.IsNullOrWhiteSpace(code) ? "财务一步入库并入账成功" : $"入库单 {code} 一步入库并入账成功", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public async Task EditSelectedAsync()
    {
        if (!ShowEditButton || Current is null) return;
        if (_dialogs.ShowInboundQuickDialog(Current, out _))
        {
            _onNotify($"入库单 {Current.Code} 修改成功", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public async Task FinanceApproveSelectedAsync()
    {
        if (!ShowFinanceApproveButton || Current is null) return;
        if (_dialogs.ShowInboundFinanceApproveDialog(Current))
        {
            _onNotify($"入库单 {Current.Code} 核价操作已完成", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public async Task ReviseSelectedAsync()
    {
        if (!ShowReviseButton || Current is null) return;
        if (_dialogs.ShowInboundReviseDialog(Current))
        {
            _onNotify($"入库单 {Current.Code} 调价已保存", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public async Task CorrectSelectedAsync()
    {
        if (!ShowCorrectButton || Current is null) return;
        if (_dialogs.ShowInboundCorrectDialog(Current))
        {
            _onNotify($"入库单 {Current.Code} 原单修正已完成", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public async Task LockSelectedAsync()
    {
        if (!ShowLockButton || Current is null) return;
        if (_dialogs.ShowDocumentLockDialog("入库单", [Current.Id], [Current.Code], isUnlock: false, _apiClient.LockInboundReceiptsAsync))
        {
            _onNotify($"入库单 {Current.Code} 已锁定", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public async Task UnlockSelectedAsync()
    {
        if (!ShowUnlockButton || Current is null) return;
        if (_dialogs.ShowDocumentLockDialog("入库单", [Current.Id], [Current.Code], isUnlock: true, _apiClient.LockInboundReceiptsAsync))
        {
            _onNotify($"入库单 {Current.Code} 已解锁", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public void ViewRecordSelected()
    {
        if (!ShowRecordButton || Current is null) return;
        _dialogs.ShowInboundRecordDialog(Current, CanViewPrice);
    }

    [RelayCommand]
    public async Task DeleteSelectedAsync()
    {
        if (!ShowDeleteButton || Current is null) return;
        if (_dialogs.ShowInboundRemoveDialog(Current))
        {
            _onNotify($"入库单 {Current.Code} 已删除", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public void ShowQrCode()
    {
        if (!CanQrOrCopy || Current is null) return;
        var meta = $"{(InboundDomainHelper.IsReturnType(Current.Type) ? "客户" : "供应商")}：{Current.PartnerDisplayName}    类型：{Current.Type}";
        _dialogs.ShowDocumentQrCode("入库单号二维码", Current.Code, meta);
    }

    [RelayCommand]
    public void CopyCode()
    {
        if (!CanQrOrCopy || Current is null) return;
        if (_clipboard is not null)
        {
            _clipboard.SetText(Current.Code);
            _onNotify($"已复制入库单号 {Current.Code}", false);
        }
    }

    [RelayCommand]
    public void ViewAttachments()
    {
        if (!CanViewAttachments || Current is null) return;
        _dialogs.ShowAttachments($"入库单附件 · {Current.Code}", Current.Annex);
    }

    public void Dispose()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
    }
}
