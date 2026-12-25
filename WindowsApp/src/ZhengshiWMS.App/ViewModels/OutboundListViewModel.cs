using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.ViewModels;

public sealed record PriceStatusFilterOption(string Value, string Label);

public sealed class OutboundOrderRowVm
{
    private readonly bool _canViewPrice;

    public OutboundOrderItem Raw { get; }

    public string Code => Raw.Code;
    public string Type => Raw.Type;
    public string Status => Raw.Status;
    public string CustomerName => Raw.CustomerName;
    public string OperatingEntityDisplayName => string.IsNullOrWhiteSpace(Raw.OperatingEntityDisplayName) ? "-" : Raw.OperatingEntityDisplayName;
    public string CarrierName => string.IsNullOrWhiteSpace(Raw.CarrierName) ? "-" : Raw.CarrierName;
    public string CostDisplay => _canViewPrice
        ? $"¥{OutboundDomainHelper.FormatMoney3(Raw.CarrierCost)} / ¥{OutboundDomainHelper.FormatMoney3(Raw.OtherCost)}"
        : "-";
    public string AmountText => _canViewPrice ? OutboundDomainHelper.FormatMoney3(Raw.TotalAmount) : "—";
    public string DepartureText => BeijingTime.FormatDateTime(Raw.DepartureTime);
    public string ReceiptText => BeijingTime.FormatDateTime(Raw.ReceiptTime);
    public string Remark => Raw.Remark;
    public int AnnexCount => Raw.Annex?.Count ?? 0;
    public bool HasLockFlags => Raw.LockFlags is { Count: > 0 };
    public string LockFlagsText => _canViewPrice ? OutboundDomainHelper.FormatLockFlagsSummary(Raw.LockFlags) : string.Empty;
    public bool HasUnpriced => _canViewPrice && OutboundDomainHelper.HasUnpricedMaterial(Raw);

    public string ProgressBadge
    {
        get
        {
            if (Raw.Status == OutboundStatuses.Dispatched)
            {
                return string.IsNullOrWhiteSpace(Raw.RejectReason) ? "待现场签收" : $"财务退回：{Raw.RejectReason}";
            }
            var parts = new List<string>();
            if (Raw.FinanceStatus == "pending_review") parts.Add("待财务核价");
            else if (HasUnpriced) parts.Add(Raw.UnpricedLineCount > 0 ? $"含未定价({Raw.UnpricedLineCount}项)" : "含未定价");
            else if (Raw.FinanceStatus == "approved") parts.Add("已核价");

            if (Raw.DeliveryHasMark) parts.Add("纸单有涂改");
            else if (Raw.DeliveryChanged) parts.Add("实交有调整");

            if (!string.IsNullOrWhiteSpace(LockFlagsText))
            {
                parts.Add($"[{LockFlagsText}]");
            }
            return parts.Count > 0 ? string.Join(" · ", parts) : "已签收";
        }
    }

    public OutboundOrderRowVm(OutboundOrderItem raw, bool canViewPrice = true)
    {
        Raw = raw;
        _canViewPrice = canViewPrice;
    }
}

public sealed partial class OutboundListViewModel : ObservableObject, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly UserSession _session;
    private readonly IDialogService _dialogs;
    private readonly Action _onOpenNewDispatch;
    private readonly Action<OutboundOrderItem> _onOpenEditDispatch;
    private readonly Action _onOpenFastReceipt;
    private readonly Action<string, bool> _onNotify;

    private CancellationTokenSource? _listCts;
    private CancellationTokenSource? _materialsCts;
    private CancellationTokenSource? _badgesCts;

    public ObservableCollection<OutboundOrderRowVm> Orders { get; } = [];
    public ObservableCollection<OutboundOrderMaterial> SelectedMaterials { get; } = [];
    public ObservableCollection<CustomerItem> CustomerFilterOptions { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityFilterOptions { get; } = [];

    public IReadOnlyList<string> OrderTypeOptions { get; } = ["全部类型", OutboundTypes.Sale, OutboundTypes.Sample, OutboundTypes.Gift];
    public IReadOnlyList<PriceStatusFilterOption> PriceStatusOptions { get; } =
    [
        new("", "全部定价状态"),
        new("has_unpriced", "含未定价物料"),
        new("fully_priced", "已全部定价")
    ];
    public IReadOnlyList<int> PageSizeOptions { get; } = [10, 20, 50];

    [ObservableProperty] private string _scanCode = string.Empty;
    [ObservableProperty] private string _scanHint = "扫码枪扫送货单二维码，或输入单号按回车即可快速查单";
    [ObservableProperty] private bool _scanHitPendingReceipt;
    [ObservableProperty] private bool _isAdvancedFilterOpen;

    [ObservableProperty] private int _queueIndex; // 0: 待签收, 1: 待核价, 2: 已签收, 3: 全部
    [ObservableProperty] private long _pendingReceiptCount;
    [ObservableProperty] private long _pendingFinanceCount;
    [ObservableProperty] private string _filterCode = string.Empty;
    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _selectedType = "全部类型";
    [ObservableProperty] private PriceStatusFilterOption _selectedPriceStatus;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private DateTime? _startDate;
    [ObservableProperty] private DateTime? _endDate;

    [ObservableProperty] private OutboundOrderRowVm? _selectedOrder;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private string _jumpPageText = "1";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isLoadingMaterials;
    [ObservableProperty] private bool _isActionBusy;
    [ObservableProperty] private string _summaryText = "正在加载发货单……";

    public bool ShowPriceColumn { get; }
    public bool CanDispatch { get; }
    public bool CanEditUnsigned { get; }
    public bool CanReceipt { get; }
    public bool CanFastOutbound { get; }
    public bool CanFinanceApprove { get; }
    public bool CanDelete { get; }

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling((double)TotalCount / Math.Max(1, PageSize));
    public string PageSummary => $"共 {TotalCount} 张单据 · 第 {CurrentPage} / {TotalPages} 页";

    public string PendingSignQueueLabel => PendingReceiptCount > 0 ? $"待签收 ({PendingReceiptCount})" : "待签收";
    public string PendingFinanceQueueLabel => PendingFinanceCount > 0 ? $"待财务核价 ({PendingFinanceCount})" : "待财务核价";
    public bool ShowPriceStatusFilter => ShowPriceColumn && QueueIndex != 0;

    public bool HasSelectedOrder => SelectedOrder is not null;
    public bool CanEditSelected => HasSelectedOrder && CanEditUnsigned && SelectedOrder!.Raw.Status == OutboundStatuses.Dispatched && !SelectedOrder.Raw.InventoryDeducted && !IsActionBusy;
    public bool CanReceiptSelected => HasSelectedOrder && CanReceipt && SelectedOrder!.Raw.Status == OutboundStatuses.Dispatched && !IsActionBusy;
    public bool CanFinanceApproveSelected => HasSelectedOrder && CanFinanceApprove && OutboundDomainHelper.NeedsFinanceApprove(SelectedOrder!.Raw) && !IsActionBusy;
    public bool CanReviseSelected => HasSelectedOrder && CanFinanceApprove && SelectedOrder!.Raw.Status == OutboundStatuses.Signed && !OutboundDomainHelper.NeedsFinanceApprove(SelectedOrder.Raw) && !IsActionBusy;
    public bool CanCorrectSelected => HasSelectedOrder && CanFinanceApprove && SelectedOrder!.Raw.Status == OutboundStatuses.Signed && !SelectedOrder.Raw.InventoryDeducted && !IsActionBusy;
    public bool CanLockSelected => HasSelectedOrder && CanFinanceApprove && SelectedOrder!.Raw.Status == OutboundStatuses.Signed && !SelectedOrder.HasLockFlags && !IsActionBusy;
    public bool CanUnlockSelected => HasSelectedOrder && CanFinanceApprove && SelectedOrder!.Raw.Status == OutboundStatuses.Signed && SelectedOrder.HasLockFlags && !IsActionBusy;
    public bool CanDeleteSelected => HasSelectedOrder && CanDelete && !IsActionBusy;
    public bool CanViewAttachments => HasSelectedOrder && SelectedOrder!.AnnexCount > 0 && !IsActionBusy;
    public bool CanPrintOrQr => HasSelectedOrder && !IsActionBusy;

    public bool ShowFinanceApproveButton => CanFinanceApprove && (!HasSelectedOrder || SelectedOrder!.Raw.Status != OutboundStatuses.Signed || OutboundDomainHelper.NeedsFinanceApprove(SelectedOrder.Raw));
    public bool ShowReviseButton => CanFinanceApprove && HasSelectedOrder && SelectedOrder!.Raw.Status == OutboundStatuses.Signed && !OutboundDomainHelper.NeedsFinanceApprove(SelectedOrder.Raw);
    public bool ShowLockButton => CanFinanceApprove && (!HasSelectedOrder || !SelectedOrder!.HasLockFlags);
    public bool ShowUnlockButton => CanFinanceApprove && HasSelectedOrder && SelectedOrder!.HasLockFlags;

    public string SelectedMetaSummary
    {
        get
        {
            if (SelectedOrder is null) return string.Empty;
            var raw = SelectedOrder.Raw;
            var parts = new List<string> { $"单号：{raw.Code}" };
            if (!string.IsNullOrWhiteSpace(raw.CarrierName))
            {
                parts.Add($"承运商：{raw.CarrierName}");
            }
            if (ShowPriceColumn)
            {
                parts.Add($"运费/其他：¥{OutboundDomainHelper.FormatMoney3(raw.CarrierCost)} / ¥{OutboundDomainHelper.FormatMoney3(raw.OtherCost)}");
                if (!string.IsNullOrWhiteSpace(SelectedOrder.LockFlagsText))
                {
                    var lockRemark = string.IsNullOrWhiteSpace(raw.LockRemark) ? string.Empty : $"（{raw.LockRemark}）";
                    parts.Add($"锁定：{SelectedOrder.LockFlagsText}{lockRemark}");
                }
            }
            return string.Join("  ｜  ", parts);
        }
    }

    public bool IsQueuePendingSign => QueueIndex == 0;
    public bool IsQueuePendingFinance => QueueIndex == 1;
    public bool IsQueueSigned => QueueIndex == 2;
    public bool IsQueueAll => QueueIndex == 3;
    public string FilterToggleText => IsAdvancedFilterOpen ? "收起筛选 ▲" : "更多筛选 ▼";

    partial void OnIsAdvancedFilterOpenChanged(bool value) => OnPropertyChanged(nameof(FilterToggleText));

    [RelayCommand]
    private void ToggleAdvancedFilter() => IsAdvancedFilterOpen = !IsAdvancedFilterOpen;

    public OutboundListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action onOpenNewDispatch,
        Action<OutboundOrderItem> onOpenEditDispatch,
        Action onOpenFastReceipt,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _session = session;
        _dialogs = dialogs;
        _onOpenNewDispatch = onOpenNewDispatch;
        _onOpenEditDispatch = onOpenEditDispatch;
        _onOpenFastReceipt = onOpenFastReceipt;
        _onNotify = onNotify;

        _selectedPriceStatus = PriceStatusOptions[0];

        var buttons = session.Permissions.Buttons;
        ShowPriceColumn = PermissionChecker.CanViewOutboundPrice(buttons);
        CanDispatch = PermissionChecker.CanDispatchOutbound(buttons);
        CanEditUnsigned = PermissionChecker.CanEditUnsignedOutbound(buttons);
        CanReceipt = PermissionChecker.CanReceiptOutbound(buttons);
        CanFastOutbound = PermissionChecker.CanFastOutbound(buttons);
        CanFinanceApprove = PermissionChecker.CanFinanceApproveOutbound(buttons);
        CanDelete = PermissionChecker.CanDeleteOutbound(buttons);
    }

    private bool _initialized;

    public async Task InitializeAsync()
    {
        _initialized = true;
        _ = LoadCustomerOptionsAsync();
        _ = LoadOperatingEntityOptionsAsync();
        await LoadOrdersAsync();
    }

    public Task EnsureInitializedAsync()
        => _initialized ? Task.CompletedTask : InitializeAsync();

    public async Task LocateOrderAsync(string orderCode)
    {
        if (!_initialized)
        {
            _initialized = true;
            _ = LoadCustomerOptionsAsync();
            _ = LoadOperatingEntityOptionsAsync();
        }
        ScanCode = orderCode?.Trim() ?? string.Empty;
        await ScanLookupAsync();
    }

    public Task RefreshAsync() => LoadOrdersAsync();

    [RelayCommand]
    private async Task SwitchQueueAsync(string indexStr)
    {
        if (!int.TryParse(indexStr, out var idx)) return;
        QueueIndex = idx;
        if (idx == 0)
        {
            SelectedPriceStatus = PriceStatusOptions[0];
        }
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    partial void OnQueueIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsQueuePendingSign));
        OnPropertyChanged(nameof(IsQueuePendingFinance));
        OnPropertyChanged(nameof(IsQueueSigned));
        OnPropertyChanged(nameof(IsQueueAll));
        OnPropertyChanged(nameof(ShowPriceStatusFilter));
    }

    partial void OnPendingReceiptCountChanged(long value) => OnPropertyChanged(nameof(PendingSignQueueLabel));
    partial void OnPendingFinanceCountChanged(long value) => OnPropertyChanged(nameof(PendingFinanceQueueLabel));

    partial void OnPageSizeChanged(int value)
    {
        CurrentPage = 1;
        _ = LoadOrdersAsync();
    }

    partial void OnSelectedOrderChanged(OutboundOrderRowVm? value)
    {
        NotifyActionStates();
        _ = LoadSelectedMaterialsAsync(value?.Raw);
    }

    partial void OnIsActionBusyChanged(bool value) => NotifyActionStates();

    private void NotifyActionStates()
    {
        OnPropertyChanged(nameof(HasSelectedOrder));
        OnPropertyChanged(nameof(CanEditSelected));
        OnPropertyChanged(nameof(CanReceiptSelected));
        OnPropertyChanged(nameof(CanFinanceApproveSelected));
        OnPropertyChanged(nameof(CanReviseSelected));
        OnPropertyChanged(nameof(CanCorrectSelected));
        OnPropertyChanged(nameof(CanLockSelected));
        OnPropertyChanged(nameof(CanUnlockSelected));
        OnPropertyChanged(nameof(CanDeleteSelected));
        OnPropertyChanged(nameof(CanViewAttachments));
        OnPropertyChanged(nameof(CanPrintOrQr));
        OnPropertyChanged(nameof(ShowFinanceApproveButton));
        OnPropertyChanged(nameof(ShowReviseButton));
        OnPropertyChanged(nameof(ShowLockButton));
        OnPropertyChanged(nameof(ShowUnlockButton));
        OnPropertyChanged(nameof(SelectedMetaSummary));
    }

    private async Task LoadCustomerOptionsAsync()
    {
        try
        {
            var customers = await _apiClient.GetCustomersAsync();
            CustomerFilterOptions.Clear();
            CustomerFilterOptions.Add(new CustomerItem { Id = string.Empty, Name = "全部客户" });
            foreach (var c in customers)
            {
                CustomerFilterOptions.Add(c);
            }
            SelectedCustomer = CustomerFilterOptions[0];
        }
        catch
        {
            // 客户筛选项加载失败不阻塞列表主加载
        }
    }

    private async Task LoadOperatingEntityOptionsAsync()
    {
        try
        {
            var entities = await _apiClient.GetOperatingEntityOptionsAsync("all");
            OperatingEntityFilterOptions.Clear();
            OperatingEntityFilterOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部经营主体", ShortName = "全部经营主体" });
            foreach (var e in entities)
            {
                OperatingEntityFilterOptions.Add(e);
            }
            SelectedOperatingEntity = OperatingEntityFilterOptions[0];
        }
        catch
        {
            // 经营主体筛选项加载失败不阻塞列表主加载
        }
    }

    [RelayCommand]
    private async Task QueryAsync()
    {
        if (StartDate.HasValue && EndDate.HasValue && StartDate.Value.Date > EndDate.Value.Date)
        {
            _dialogs.ShowWarning("日期范围无效", "签收开始日期不能晚于签收结束日期。");
            return;
        }
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task ResetFiltersAsync()
    {
        FilterCode = string.Empty;
        FilterModel = string.Empty;
        SelectedType = "全部类型";
        SelectedPriceStatus = PriceStatusOptions[0];
        SelectedCustomer = CustomerFilterOptions.FirstOrDefault();
        SelectedOperatingEntity = OperatingEntityFilterOptions.FirstOrDefault();
        StartDate = null;
        EndDate = null;
        ScanCode = string.Empty;
        ScanHitPendingReceipt = false;
        ScanHint = "支持 USB 扫码枪直接扫描 A5 送货单二维码，回车自动定位单据。";
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task ScanLookupAsync()
    {
        var code = ScanCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(code))
        {
            ScanHint = "请输入或扫描送货单号。";
            return;
        }

        QueueIndex = 3; // 切到全部队列确保不会因状态过滤漏掉
        FilterCode = code;
        CurrentPage = 1;
        await LoadOrdersAsync();

        var exact = Orders.FirstOrDefault(x => string.Equals(x.Code.Trim(), code, StringComparison.OrdinalIgnoreCase))
                    ?? Orders.FirstOrDefault();
        if (exact is null)
        {
            ScanHitPendingReceipt = false;
            ScanHint = $"未查询到单号「{code}」，请检查是否已输入完整或单据不存在。";
            _onNotify($"未找到单号 {code}", true);
            return;
        }

        SelectedOrder = exact;
        if (exact.Status == OutboundStatuses.Dispatched)
        {
            ScanHitPendingReceipt = true;
            ScanHint = $"已定位待签收单据 {exact.Code}（客户：{exact.CustomerName}），请核对后点击「确认签收」或「打印送货单」。";
            _onNotify($"扫码命中待签收单据 {exact.Code}", false);
        }
        else
        {
            ScanHitPendingReceipt = false;
            ScanHint = $"已定位单据 {exact.Code}（客户：{exact.CustomerName} · 当前状态：{exact.Status}）。";
            _onNotify($"扫码定位单据 {exact.Code}（{exact.Status}）", false);
        }
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (CurrentPage <= 1) return;
        CurrentPage--;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (CurrentPage >= TotalPages) return;
        CurrentPage++;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task JumpToPageAsync()
    {
        if (!int.TryParse(JumpPageText?.Trim(), out var target))
        {
            JumpPageText = CurrentPage.ToString();
            return;
        }
        CurrentPage = Math.Clamp(target, 1, TotalPages);
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private void NewDispatch() => _onOpenNewDispatch();

    [RelayCommand]
    private void OpenFastReceipt() => _onOpenFastReceipt();

    [RelayCommand]
    private void EditSelected()
    {
        if (SelectedOrder is null || !CanEditSelected) return;
        _onOpenEditDispatch(SelectedOrder.Raw);
    }

    [RelayCommand]
    private async Task PrintSelectedAsync()
    {
        if (SelectedOrder is null || IsActionBusy) return;
        var order = SelectedOrder.Raw;
        IsActionBusy = true;
        _onNotify($"正在读取送货单 {order.Code} 最新明细准备打印……", false);
        try
        {
            var materials = await _apiClient.GetOutboundMaterialsAsync(order.Code);
            var companyName = DeliveryPrintTitleResolver.Resolve(order, _session.CompanyName);
            if (string.IsNullOrWhiteSpace(companyName))
            {
                try
                {
                    var profile = await _apiClient.GetProfileAsync();
                    companyName = DeliveryPrintTitleResolver.Resolve(order, profile.CompanyName);
                }
                catch { }
            }
            var doc = new DeliveryPrintDocument(order, materials, companyName);
            _dialogs.ShowDeliveryPrintPreview(doc);
            _onNotify($"已关闭 {order.Code} 打印预览", false);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("无法生成送货单", ApiErrorFormatter.Format(ex));
        }
        finally
        {
            IsActionBusy = false;
        }
    }

    [RelayCommand]
    private void ShowQrCode()
    {
        if (SelectedOrder is null) return;
        var order = SelectedOrder.Raw;
        _dialogs.ShowOrderQrCode(order, () => _ = PrintSelectedAsync());
    }

    [RelayCommand]
    private async Task ConfirmReceiptSelectedAsync()
    {
        if (SelectedOrder is null || !CanReceiptSelected) return;
        var order = SelectedOrder.Raw;
        if (_dialogs.ShowConfirmReceiptDialog(order))
        {
            ScanHitPendingReceipt = false;
            _onNotify($"送货单 {order.Code} 已确认签收，流转至财务【待核价】", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task FinanceApproveSelectedAsync()
    {
        if (SelectedOrder is null || !CanFinanceApproveSelected) return;
        var order = SelectedOrder.Raw;
        if (_dialogs.ShowOutboundFinanceApproveDialog(order))
        {
            _onNotify($"出库单 {order.Code} 财务核价操作已完成", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task ReviseSelectedAsync()
    {
        if (SelectedOrder is null || !CanReviseSelected) return;
        var order = SelectedOrder.Raw;
        if (_dialogs.ShowOutboundReviseDialog(order))
        {
            _onNotify($"出库单 {order.Code} 单价已调整", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task CorrectSelectedAsync()
    {
        if (SelectedOrder is null || !CanCorrectSelected) return;
        var order = SelectedOrder.Raw;
        if (_dialogs.ShowOutboundCorrectDialog(order))
        {
            _onNotify($"出库单 {order.Code} 原单修正已完成", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task LockSelectedAsync()
    {
        if (SelectedOrder is null || !CanLockSelected) return;
        var order = SelectedOrder.Raw;
        var ok = _dialogs.ShowDocumentLockDialog(
            "出库单",
            [order.Id],
            [order.Code],
            isUnlock: false,
            submitAction: (req, ct) => _apiClient.LockOutboundAsync(req, ct));
        if (ok)
        {
            _onNotify($"出库单 {order.Code} 已锁定", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task UnlockSelectedAsync()
    {
        if (SelectedOrder is null || !CanUnlockSelected) return;
        var order = SelectedOrder.Raw;
        var ok = _dialogs.ShowDocumentLockDialog(
            "出库单",
            [order.Id],
            [order.Code],
            isUnlock: true,
            submitAction: (req, ct) => _apiClient.LockOutboundAsync(req, ct));
        if (ok)
        {
            _onNotify($"出库单 {order.Code} 已授权解锁", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        if (SelectedOrder is null || !CanDeleteSelected) return;
        var order = SelectedOrder.Raw;
        if (_dialogs.ShowOutboundRemoveDialog(order))
        {
            _onNotify($"出库单 {order.Code} 已删除并刷新列表", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private void ViewAttachments()
    {
        if (SelectedOrder is null || SelectedOrder.AnnexCount == 0) return;
        _dialogs.ShowAttachments($"签字回单 - {SelectedOrder.Code}", SelectedOrder.Raw.Annex);
    }

    private async Task LoadOrdersAsync()
    {
        _listCts?.Cancel();
        _listCts?.Dispose();
        _listCts = new CancellationTokenSource();
        var ct = _listCts.Token;

        IsLoading = true;
        SummaryText = "正在查询线上发货单……";

        var query = new OutboundOrdersQuery
        {
            Page = CurrentPage,
            Size = PageSize,
            Code = FilterCode?.Trim(),
            Model = FilterModel?.Trim(),
            Type = SelectedType == "全部类型" ? null : SelectedType,
            PriceStatus = ShowPriceStatusFilter && !string.IsNullOrWhiteSpace(SelectedPriceStatus?.Value) ? SelectedPriceStatus.Value : null,
            CustomerId = string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? null : SelectedCustomer.Id,
            OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
            StartTime = StartDate.HasValue ? BeijingTime.FormatDate(StartDate.Value) : null,
            EndTime = EndDate.HasValue ? BeijingTime.FormatDate(EndDate.Value) : null
        };

        switch (QueueIndex)
        {
            case 0:
                query.Status = OutboundStatuses.Dispatched;
                break;
            case 1:
                query.Status = OutboundStatuses.Signed;
                query.PendingFinance = 1;
                break;
            case 2:
                query.Status = OutboundStatuses.Signed;
                break;
        }

        try
        {
            var prevCode = SelectedOrder?.Code;
            var page = await _apiClient.GetOutboundOrdersAsync(query, ct);
            if (ct.IsCancellationRequested) return;

            Orders.Clear();
            foreach (var item in page.List)
            {
                Orders.Add(new OutboundOrderRowVm(item, ShowPriceColumn));
            }

            TotalCount = page.Total;
            JumpPageText = CurrentPage.ToString();
            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(PageSummary));
            SummaryText = Orders.Count == 0
                ? "当前筛选条件下没有发货单。"
                : $"已加载 {Orders.Count} 条记录（共 {TotalCount} 条）";

            SelectedOrder = Orders.FirstOrDefault(x => string.Equals(x.Code, prevCode, StringComparison.OrdinalIgnoreCase))
                            ?? Orders.FirstOrDefault();

            _ = RefreshBadgesAsync();
        }
        catch (OperationCanceledException)
        {
            // 旧查询被新查询取消
        }
        catch (Exception ex)
        {
            SummaryText = $"查询失败：{ApiErrorFormatter.Format(ex)}";
            _onNotify(SummaryText, true);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
            }
        }
    }

    public async Task RefreshBadgesAsync()
    {
        _badgesCts?.Cancel();
        _badgesCts?.Dispose();
        _badgesCts = new CancellationTokenSource();
        var ct = _badgesCts.Token;

        try
        {
            var pendingSignTask = _apiClient.GetOutboundOrdersAsync(new OutboundOrdersQuery
            {
                Page = 1,
                Size = 5,
                Status = OutboundStatuses.Dispatched
            }, ct);

            Task<PaginateData<OutboundOrderItem>>? pendingFinanceTask = CanFinanceApprove
                ? _apiClient.GetOutboundOrdersAsync(new OutboundOrdersQuery
                {
                    Page = 1,
                    Size = 5,
                    Status = OutboundStatuses.Signed,
                    PendingFinance = 1
                }, ct)
                : null;

            var signPage = await pendingSignTask;
            if (!ct.IsCancellationRequested)
            {
                PendingReceiptCount = signPage.Total;
            }

            if (pendingFinanceTask is not null)
            {
                var finPage = await pendingFinanceTask;
                if (!ct.IsCancellationRequested)
                {
                    PendingFinanceCount = finPage.Total;
                }
            }
        }
        catch
        {
            // 角标刷新失败静默忽略，不影响主工作流
        }
    }

    private async Task LoadSelectedMaterialsAsync(OutboundOrderItem? order)
    {
        _materialsCts?.Cancel();
        _materialsCts?.Dispose();
        _materialsCts = null;
        SelectedMaterials.Clear();

        if (order is null || string.IsNullOrWhiteSpace(order.Code))
        {
            return;
        }

        _materialsCts = new CancellationTokenSource();
        var ct = _materialsCts.Token;
        IsLoadingMaterials = true;
        try
        {
            var mats = await _apiClient.GetOutboundMaterialsAsync(order.Code, ct);
            if (ct.IsCancellationRequested) return;
            foreach (var m in mats)
            {
                SelectedMaterials.Add(m);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _onNotify($"加载单据明细失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoadingMaterials = false;
            }
        }
    }

    public void Dispose()
    {
        _listCts?.Cancel();
        _listCts?.Dispose();
        _materialsCts?.Cancel();
        _materialsCts?.Dispose();
        _badgesCts?.Cancel();
        _badgesCts?.Dispose();
    }
}
