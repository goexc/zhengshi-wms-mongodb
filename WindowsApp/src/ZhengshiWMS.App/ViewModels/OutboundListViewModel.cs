using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.ViewModels;

public sealed record PriceStatusFilterOption(string Value, string Label);

public sealed record OutboundVoucherPermissions(
    bool CanViewPrice,
    bool CanEditUnsigned,
    bool CanReceipt,
    bool CanFinanceApprove,
    bool CanDelete)
{
    public static readonly OutboundVoucherPermissions Default = new(true, false, false, false, false);
}

public sealed class OutboundVoucherMaterialRowVm
{
    public int DisplayIndex { get; }
    public string Name { get; }
    public string Model { get; }
    public string Specification { get; }
    public string Unit { get; }
    public string QuantityText { get; }
    public string? DispatchDiffText { get; }
    public bool IsAddedOnSite { get; }
    public bool HasDispatchDiff => !string.IsNullOrEmpty(DispatchDiffText);
    public bool CanViewPrice { get; }
    public string UnitPriceText { get; }
    public bool IsUnpriced { get; }
    public string LineAmountText { get; }
    public bool IsEvenRow { get; }

    public OutboundVoucherMaterialRowVm(
        OutboundOrderItem order,
        OutboundOrderMaterial row,
        int rowPosition,
        bool canViewPrice)
    {
        DisplayIndex = row.Index > 0 ? row.Index : rowPosition + 1;
        Name = string.IsNullOrWhiteSpace(row.Name) ? "-" : row.Name;
        Model = string.IsNullOrWhiteSpace(row.Model) ? "-" : row.Model;
        Specification = string.IsNullOrWhiteSpace(row.Specification) ? "-" : row.Specification;
        Unit = string.IsNullOrWhiteSpace(row.Unit) ? "-" : row.Unit;
        QuantityText = OutboundDomainHelper.FormatQty(row.Quantity);

        var origQty = OutboundDomainHelper.GetOriginalDispatchQty(order, row);
        if (origQty == -1m)
        {
            IsAddedOnSite = true;
            DispatchDiffText = "现场新增";
        }
        else if (origQty.HasValue)
        {
            DispatchDiffText = $"原发 {OutboundDomainHelper.FormatQty(origQty.Value)}";
        }

        CanViewPrice = canViewPrice;
        IsUnpriced = canViewPrice && OutboundDomainHelper.IsReceivableType(order.Type) && row.Price <= 0m;
        UnitPriceText = canViewPrice ? OutboundDomainHelper.FormatUnitPrice(row.Price) : string.Empty;
        LineAmountText = canViewPrice ? OutboundDomainHelper.FormatMoney3(row.Quantity * row.Price) : string.Empty;
        IsEvenRow = rowPosition % 2 == 1;
    }
}

public sealed class OutboundOrderRowVm
{
    private readonly OutboundVoucherPermissions _perms;
    private BitmapSource? _qrBitmap;

    public OutboundOrderItem Raw { get; }
    public bool CanViewPrice { get; }

    public string Code => Raw.Code;
    public string Type => Raw.Type;
    public string Status => Raw.Status;
    public string CustomerName => string.IsNullOrWhiteSpace(Raw.CustomerName) ? "-" : Raw.CustomerName;
    public string OperatingEntityDisplayName => string.IsNullOrWhiteSpace(Raw.OperatingEntityDisplayName) ? "-" : Raw.OperatingEntityDisplayName;
    public string CarrierName => string.IsNullOrWhiteSpace(Raw.CarrierName) ? "-" : Raw.CarrierName;
    public string CostDisplay => CanViewPrice
        ? $"¥{OutboundDomainHelper.FormatMoney3(Raw.CarrierCost)} / ¥{OutboundDomainHelper.FormatMoney3(Raw.OtherCost)}"
        : "-";
    public string AmountText => CanViewPrice ? OutboundDomainHelper.FormatMoney3(Raw.TotalAmount) : "—";
    public string TotalAmountCurrencyText => CanViewPrice ? $"¥{OutboundDomainHelper.FormatMoney3(Raw.TotalAmount)}" : "—";
    public string ChineseUpperText => CanViewPrice ? $"人民币{MoneyPrecision.ToChineseUpper(Raw.TotalAmount)}" : string.Empty;
    public string DepartureText => BeijingTime.FormatDateTime(Raw.DepartureTime);
    public string DepartureDateText => Raw.DepartureTime > 0 ? BeijingTime.FormatDate(Raw.DepartureTime) : "-";
    public string ReceiptText => BeijingTime.FormatDateTime(Raw.ReceiptTime);
    public string ReceiptDateText => Raw.ReceiptTime > 0 ? BeijingTime.FormatDate(Raw.ReceiptTime) : "待签收";
    public bool IsReceiptPending => Raw.ReceiptTime <= 0;
    public string Remark => Raw.Remark;
    public string RemarkDisplay => string.IsNullOrWhiteSpace(Raw.Remark) ? "无" : Raw.Remark;
    public string DeliveryRemark => Raw.DeliveryRemark;
    public bool HasDeliveryRemark => !string.IsNullOrWhiteSpace(Raw.DeliveryRemark);
    public string CreatorNameDisplay => string.IsNullOrWhiteSpace(Raw.CreatorName) ? "—" : Raw.CreatorName;
    public string DeliveredByDisplay => string.IsNullOrWhiteSpace(Raw.DeliveredBy) ? "—" : Raw.DeliveredBy;
    public string ApprovedByDisplay => string.IsNullOrWhiteSpace(Raw.ApprovedBy)
        ? "—"
        : (Raw.ApprovedAt > 0
            ? $"{Raw.ApprovedBy}（{BeijingTime.FormatDateTime(Raw.ApprovedAt)}）"
            : Raw.ApprovedBy);

    public int AnnexCount => Raw.Annex?.Count ?? 0;
    public bool HasAnnex => AnnexThumbs.Count > 0;
    public string AnnexHeading => $"签收回单附件（{AnnexThumbs.Count} 张，点击查看大图）";
    public bool HasLockFlags => Raw.LockFlags is { Count: > 0 };
    public string LockFlagsText => CanViewPrice ? OutboundDomainHelper.FormatLockFlagsSummary(Raw.LockFlags) : string.Empty;
    public bool HasUnpriced => CanViewPrice && OutboundDomainHelper.HasUnpricedMaterial(Raw);
    public string SerialCodeText => $"No. {Raw.Code}";
    public string VoucherSubtitle => CanViewPrice ? "销货发货凭证 · 财务核验联" : "仓库发货凭证 · 无价随货联";
    public string SignedSubStatusText => OutboundDomainHelper.GetSignedSubStatusText(Raw);
    public bool HasSignedSubStatus => !string.IsNullOrEmpty(SignedSubStatusText);

    public string StampText { get; }
    public Brush StampBrush { get; }
    public string VerticalStubText { get; }

    public IReadOnlyList<VoucherBadgeVm> ToolbarFlags { get; }
    public IReadOnlyList<VoucherBadgeVm> MastheadChips { get; }
    public IReadOnlyList<OutboundVoucherMaterialRowVm> MaterialRows { get; }
    public bool HasMaterials => MaterialRows.Count > 0;
    public int MaterialCount => MaterialRows.Count;
    public string MaterialCountText => $"共 {MaterialRows.Count} 项";
    public string TotalQuantityText { get; }
    public IReadOnlyList<VoucherAnnexThumbVm> AnnexThumbs { get; }

    public BitmapSource? QrBitmap => _qrBitmap ??= VoucherVisualHelper.GetOrCreateQrBitmap(Raw.Code);

    // 纸单顶部逐单精准互斥操作按钮可见性（1:1 对齐 web/src/views/outbound/receipt/index.vue）
    public bool IsDispatched => string.Equals(Raw.Status, OutboundStatuses.Dispatched, StringComparison.Ordinal);
    public bool IsSigned => string.Equals(Raw.Status, OutboundStatuses.Signed, StringComparison.Ordinal);
    public bool ShowEditButton => IsDispatched && _perms.CanEditUnsigned && !Raw.InventoryDeducted;
    public bool ShowReceiptButton => IsDispatched && _perms.CanReceipt;
    public bool ShowFinanceApproveButton => IsSigned && _perms.CanFinanceApprove && OutboundDomainHelper.NeedsFinanceApprove(Raw);
    public bool ShowReviseButton => IsSigned && _perms.CanFinanceApprove && !OutboundDomainHelper.NeedsFinanceApprove(Raw);
    public bool ShowCorrectButton => IsSigned && _perms.CanFinanceApprove && !Raw.InventoryDeducted;
    public bool ShowLockButton => IsSigned && _perms.CanFinanceApprove && !HasLockFlags;
    public bool ShowUnlockButton => IsSigned && _perms.CanFinanceApprove && HasLockFlags;
    public bool ShowDeleteButton => _perms.CanDelete;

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

    public OutboundOrderRowVm(
        OutboundOrderItem raw,
        bool canViewPrice = true,
        OutboundVoucherPermissions? perms = null,
        IWmsApiClient? apiClient = null)
    {
        Raw = raw;
        CanViewPrice = canViewPrice;
        _perms = perms ?? OutboundVoucherPermissions.Default with { CanViewPrice = canViewPrice };

        var (stampText, stampTone) = OutboundDomainHelper.GetStampInfo(raw);
        StampText = stampText;
        StampBrush = VoucherVisualHelper.StampBrush(stampTone);
        VerticalStubText = VoucherVisualHelper.ToVerticalStub(
            canViewPrice ? "黄联 · 仓库出库 / 财务核验凭证" : "黄联 · 仓库发货 / 现场签收凭证");

        var flags = new List<VoucherBadgeVm>();
        if (raw.DeliveryHasMark)
        {
            flags.Add(VoucherVisualHelper.DangerSolidTag("纸单有涂改"));
        }
        else if (raw.DeliveryChanged)
        {
            flags.Add(VoucherVisualHelper.WarningSolidTag("现场有改数"));
        }
        if (HasUnpriced)
        {
            var cnt = OutboundDomainHelper.GetUnpricedCount(raw);
            flags.Add(VoucherVisualHelper.DangerPlainTag(cnt > 0 ? $"含未定价产品（{cnt} 项）" : "含未定价产品"));
        }
        if (!string.IsNullOrWhiteSpace(raw.RejectReason))
        {
            flags.Add(VoucherVisualHelper.DangerPlainTag($"退回原因：{raw.RejectReason}"));
        }
        if (canViewPrice && raw.LockFlags is { Count: > 0 })
        {
            foreach (var f in raw.LockFlags)
            {
                flags.Add(VoucherVisualHelper.WarningPlainTag(OutboundDomainHelper.LockFlagLabel(f)));
            }
        }
        ToolbarFlags = flags;

        var chips = new List<VoucherBadgeVm>
        {
            VoucherVisualHelper.PaperChip(string.IsNullOrWhiteSpace(raw.Type) ? "出库单" : raw.Type, "blue")
        };
        if (canViewPrice)
        {
            if (string.IsNullOrWhiteSpace(raw.TaxMode)
                && string.Equals(raw.FinanceStatus, "pending_review", StringComparison.Ordinal))
            {
                chips.Add(VoucherVisualHelper.PaperChip("计税待核", "muted"));
            }
            else
            {
                var isExcluded = TaxModes.Normalize(raw.TaxMode) == TaxModes.Excluded;
                chips.Add(VoucherVisualHelper.PaperChip(TaxModes.Label(raw.TaxMode), isExcluded ? "muted" : "blue"));
            }
        }
        MastheadChips = chips;

        var sorted = OutboundDomainHelper.SortedMaterials(raw);
        var matRows = new List<OutboundVoucherMaterialRowVm>(sorted.Count);
        for (var i = 0; i < sorted.Count; i++)
        {
            matRows.Add(new OutboundVoucherMaterialRowVm(raw, sorted[i], i, canViewPrice));
        }
        MaterialRows = matRows;
        TotalQuantityText = OutboundDomainHelper.FormatQty(OutboundDomainHelper.SumQuantity(sorted));
        AnnexThumbs = VoucherVisualHelper.BuildAnnexThumbs(apiClient, raw.Annex, raw.Code);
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
    private readonly OutboundVoucherPermissions _voucherPermissions;

    private CancellationTokenSource? _listCts;
    private CancellationTokenSource? _materialsCts;
    private CancellationTokenSource? _badgesCts;

    public event Action? PageReloaded;

    public ObservableCollection<OutboundOrderRowVm> Orders { get; } = [];
    public ObservableCollection<OutboundOrderMaterial> SelectedMaterials { get; } = [];
    public ObservableCollection<CustomerItem> CustomerFilterOptions { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityFilterOptions { get; } = [];

    public IReadOnlyList<string> OrderTypeOptions { get; } = ["全部", OutboundTypes.Sale, OutboundTypes.Sample, OutboundTypes.Gift];
    public IReadOnlyList<PriceStatusFilterOption> PriceStatusOptions { get; } =
    [
        new("", "全部"),
        new("has_unpriced", "含未定价物料"),
        new("fully_priced", "已全部定价")
    ];
    public IReadOnlyList<int> PageSizeOptions { get; } = [10, 20, 30, 50];

    [ObservableProperty] private string _scanCode = string.Empty;
    [ObservableProperty] private string _scanHint = string.Empty;
    [ObservableProperty] private bool _scanHitPendingReceipt;
    [ObservableProperty] private bool _isAdvancedFilterOpen = true;

    public const int QueueAllIndex = 0;
    public const int QueuePendingSignIndex = 1;
    public const int QueuePendingFinanceIndex = 2;
    public const int QueueSignedIndex = 3;

    [ObservableProperty] private int _queueIndex = QueueAllIndex; // 0: 全部, 1: 待签收, 2: 待核价, 3: 已签收
    [ObservableProperty] private long _pendingReceiptCount;
    [ObservableProperty] private long _pendingFinanceCount;
    [ObservableProperty] private string _filterCode = string.Empty;
    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _selectedType = "全部";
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
    [ObservableProperty] private string _summaryText = "正在加载出库单……";

    public bool ShowPriceColumn { get; }
    public bool CanDispatch { get; }
    public bool CanEditUnsigned { get; }
    public bool CanReceipt { get; }
    public bool CanFastOutbound { get; }
    public bool CanFinanceApprove { get; }
    public bool CanDelete { get; }

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling((double)TotalCount / Math.Max(1, PageSize));
    public string PageSummary => $"共 {TotalCount} 张单据 · 第 {CurrentPage} / {TotalPages} 页";
    public bool IsEmpty => !IsLoading && Orders.Count == 0;
    public bool HasScanHint => !string.IsNullOrWhiteSpace(ScanHint);

    public bool HasPendingReceiptBadge => PendingReceiptCount > 0;
    public bool HasPendingFinanceBadge => PendingFinanceCount > 0;
    public string PendingSignQueueLabel => PendingReceiptCount > 0 ? $"待签收 ({PendingReceiptCount})" : "待签收";
    public string PendingFinanceQueueLabel => PendingFinanceCount > 0 ? $"待财务核价 ({PendingFinanceCount})" : "待财务核价";
    public bool ShowPriceStatusFilter => ShowPriceColumn && !IsQueuePendingSign;

    // 快捷筛选选中态（对齐 Web search-quick-row）
    public bool IsTypeAll => string.IsNullOrWhiteSpace(SelectedType) || SelectedType is "全部" or "全部类型";
    public bool IsTypeSale => SelectedType == OutboundTypes.Sale;
    public bool IsTypeSample => SelectedType == OutboundTypes.Sample;
    public bool IsTypeGift => SelectedType == OutboundTypes.Gift;

    public bool IsPriceAll => string.IsNullOrWhiteSpace(SelectedPriceStatus?.Value);
    public bool IsPriceUnpriced => SelectedPriceStatus?.Value == "has_unpriced";
    public bool IsPriceFullyPriced => SelectedPriceStatus?.Value == "fully_priced";

    // 保留对旧调用方/测试的选中态兼容属性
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

    public bool IsQueueAll => QueueIndex == QueueAllIndex;
    public bool IsQueuePendingSign => QueueIndex == QueuePendingSignIndex;
    public bool IsQueuePendingFinance => QueueIndex == QueuePendingFinanceIndex;
    public bool IsQueueSigned => QueueIndex == QueueSignedIndex;
    public string FilterToggleText => IsAdvancedFilterOpen ? "收起筛选 ▲" : "更多筛选 ▼";

    partial void OnIsAdvancedFilterOpenChanged(bool value) => OnPropertyChanged(nameof(FilterToggleText));
    partial void OnScanHintChanged(string value) => OnPropertyChanged(nameof(HasScanHint));
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));

    partial void OnSelectedTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsTypeAll));
        OnPropertyChanged(nameof(IsTypeSale));
        OnPropertyChanged(nameof(IsTypeSample));
        OnPropertyChanged(nameof(IsTypeGift));
    }

    partial void OnSelectedPriceStatusChanged(PriceStatusFilterOption value)
    {
        OnPropertyChanged(nameof(IsPriceAll));
        OnPropertyChanged(nameof(IsPriceUnpriced));
        OnPropertyChanged(nameof(IsPriceFullyPriced));
    }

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

        _voucherPermissions = new OutboundVoucherPermissions(
            ShowPriceColumn,
            CanEditUnsigned,
            CanReceipt,
            CanFinanceApprove,
            CanDelete);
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
        var trimmed = orderCode?.Trim() ?? string.Empty;
        ScanCode = trimmed;
        FilterCode = trimmed;
        await ScanLookupAsync();
    }

    public Task RefreshAsync() => LoadOrdersAsync();

    public async Task ChangePageAsync(int page, int pageSize)
    {
        CurrentPage = Math.Max(1, page);
        PageSize = Math.Clamp(pageSize, 5, 50);
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task SwitchQueueAsync(string indexStr)
    {
        if (!int.TryParse(indexStr, out var idx)) return;
        QueueIndex = idx;
        if (IsQueuePendingSign)
        {
            SelectedPriceStatus = PriceStatusOptions[0];
        }
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task SelectOrderTypeAsync(string? type)
    {
        SelectedType = string.IsNullOrWhiteSpace(type) ? "全部" : type;
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task SelectPriceStatusAsync(string? value)
    {
        var key = value ?? string.Empty;
        SelectedPriceStatus = PriceStatusOptions.FirstOrDefault(x => x.Value == key) ?? PriceStatusOptions[0];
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

    partial void OnPendingReceiptCountChanged(long value)
    {
        OnPropertyChanged(nameof(PendingSignQueueLabel));
        OnPropertyChanged(nameof(HasPendingReceiptBadge));
    }

    partial void OnPendingFinanceCountChanged(long value)
    {
        OnPropertyChanged(nameof(PendingFinanceQueueLabel));
        OnPropertyChanged(nameof(HasPendingFinanceBadge));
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
        SelectedType = "全部";
        SelectedPriceStatus = PriceStatusOptions[0];
        SelectedCustomer = CustomerFilterOptions.FirstOrDefault();
        SelectedOperatingEntity = OperatingEntityFilterOptions.FirstOrDefault();
        StartDate = null;
        EndDate = null;
        ScanCode = string.Empty;
        ScanHitPendingReceipt = false;
        ScanHint = string.Empty;
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task ScanLookupAsync()
    {
        var code = !string.IsNullOrWhiteSpace(FilterCode)
            ? FilterCode.Trim()
            : (ScanCode?.Trim() ?? string.Empty);

        if (string.IsNullOrWhiteSpace(code))
        {
            ScanHint = string.Empty;
            CurrentPage = 1;
            await LoadOrdersAsync();
            return;
        }

        ScanCode = code;
        QueueIndex = QueueAllIndex; // 切到全部队列确保不会因状态过滤漏掉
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
            ScanHint = $"已定位待签收单据 {exact.Code}（客户：{exact.CustomerName}），可直接点击单据右上角「现场签收」或「打印 A5」。";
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

    // ─── 逐单操作命令（纸单顶部工具栏直接绑定，同时兼容 SelectedOrder 兜底） ───

    [RelayCommand]
    private void EditOrder(OutboundOrderRowVm? row)
    {
        var target = row ?? SelectedOrder;
        if (target is null || IsActionBusy || !target.ShowEditButton) return;
        _onOpenEditDispatch(target.Raw);
    }

    [RelayCommand]
    private void EditSelected() => EditOrder(SelectedOrder);

    [RelayCommand]
    private async Task PrintOrderAsync(OutboundOrderRowVm? row)
    {
        var target = row ?? SelectedOrder;
        if (target is null || IsActionBusy) return;
        var order = target.Raw;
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
    private Task PrintSelectedAsync() => PrintOrderAsync(SelectedOrder);

    [RelayCommand]
    private void ShowOrderQrCode(OutboundOrderRowVm? row)
    {
        var target = row ?? SelectedOrder;
        if (target is null) return;
        var order = target.Raw;
        _dialogs.ShowOrderQrCode(order, () => _ = PrintOrderAsync(target));
    }

    [RelayCommand]
    private void ShowQrCode() => ShowOrderQrCode(SelectedOrder);

    [RelayCommand]
    private async Task ConfirmReceiptOrderAsync(OutboundOrderRowVm? row)
    {
        var target = row ?? SelectedOrder;
        if (target is null || IsActionBusy || !target.ShowReceiptButton) return;
        var order = target.Raw;
        if (_dialogs.ShowConfirmReceiptDialog(order))
        {
            ScanHitPendingReceipt = false;
            _onNotify($"送货单 {order.Code} 已确认签收，流转至财务【待核价】", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private Task ConfirmReceiptSelectedAsync() => ConfirmReceiptOrderAsync(SelectedOrder);

    [RelayCommand]
    private async Task FinanceApproveOrderAsync(OutboundOrderRowVm? row)
    {
        var target = row ?? SelectedOrder;
        if (target is null || IsActionBusy || !target.ShowFinanceApproveButton) return;
        var order = target.Raw;
        if (_dialogs.ShowOutboundFinanceApproveDialog(order))
        {
            _onNotify($"出库单 {order.Code} 财务核价操作已完成", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private Task FinanceApproveSelectedAsync() => FinanceApproveOrderAsync(SelectedOrder);

    [RelayCommand]
    private async Task ReviseOrderAsync(OutboundOrderRowVm? row)
    {
        var target = row ?? SelectedOrder;
        if (target is null || IsActionBusy || !target.ShowReviseButton) return;
        var order = target.Raw;
        if (_dialogs.ShowOutboundReviseDialog(order))
        {
            _onNotify($"出库单 {order.Code} 单价已调整", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private Task ReviseSelectedAsync() => ReviseOrderAsync(SelectedOrder);

    [RelayCommand]
    private async Task CorrectOrderAsync(OutboundOrderRowVm? row)
    {
        var target = row ?? SelectedOrder;
        if (target is null || IsActionBusy || !target.ShowCorrectButton) return;
        var order = target.Raw;
        if (_dialogs.ShowOutboundCorrectDialog(order))
        {
            _onNotify($"出库单 {order.Code} 原单修正已完成", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private Task CorrectSelectedAsync() => CorrectOrderAsync(SelectedOrder);

    [RelayCommand]
    private async Task LockOrderAsync(OutboundOrderRowVm? row)
    {
        var target = row ?? SelectedOrder;
        if (target is null || IsActionBusy || !target.ShowLockButton) return;
        var order = target.Raw;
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
    private Task LockSelectedAsync() => LockOrderAsync(SelectedOrder);

    [RelayCommand]
    private async Task UnlockOrderAsync(OutboundOrderRowVm? row)
    {
        var target = row ?? SelectedOrder;
        if (target is null || IsActionBusy || !target.ShowUnlockButton) return;
        var order = target.Raw;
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
    private Task UnlockSelectedAsync() => UnlockOrderAsync(SelectedOrder);

    [RelayCommand]
    private async Task DeleteOrderAsync(OutboundOrderRowVm? row)
    {
        var target = row ?? SelectedOrder;
        if (target is null || IsActionBusy || !target.ShowDeleteButton) return;
        var order = target.Raw;
        if (_dialogs.ShowOutboundRemoveDialog(order))
        {
            _onNotify($"出库单 {order.Code} 已删除并刷新列表", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private Task DeleteSelectedAsync() => DeleteOrderAsync(SelectedOrder);

    [RelayCommand]
    private void ViewAttachments()
    {
        if (SelectedOrder is null || SelectedOrder.AnnexCount == 0) return;
        _dialogs.ShowAttachments($"签字回单 - {SelectedOrder.Code}", SelectedOrder.Raw.Annex);
    }

    [RelayCommand]
    private async Task PreviewAnnexAsync(VoucherAnnexThumbVm? thumb)
    {
        if (thumb is null) return;
        if (thumb.IsImageFile)
        {
            _dialogs.ShowAttachments($"签收回单附件 - {thumb.DocumentCode}", thumb.AllAnnexes, thumb.Index);
            return;
        }
        await _dialogs.OpenAttachmentAsync(thumb.Key, thumb.AllAnnexes);
    }

    private async Task LoadOrdersAsync()
    {
        _listCts?.Cancel();
        _listCts?.Dispose();
        _listCts = new CancellationTokenSource();
        var ct = _listCts.Token;

        IsLoading = true;
        SummaryText = "正在查询线上出库纸单……";

        var query = new OutboundOrdersQuery
        {
            Page = CurrentPage,
            Size = PageSize,
            Code = FilterCode?.Trim(),
            Model = FilterModel?.Trim(),
            Type = IsTypeAll ? null : SelectedType,
            PriceStatus = ShowPriceStatusFilter && !string.IsNullOrWhiteSpace(SelectedPriceStatus?.Value) ? SelectedPriceStatus.Value : null,
            CustomerId = string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? null : SelectedCustomer.Id,
            OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
            StartTime = StartDate.HasValue ? BeijingTime.FormatDate(StartDate.Value) : null,
            EndTime = EndDate.HasValue ? BeijingTime.FormatDate(EndDate.Value) : null
        };

        switch (QueueIndex)
        {
            case QueuePendingSignIndex:
                query.Status = OutboundStatuses.Dispatched;
                break;
            case QueuePendingFinanceIndex:
                query.Status = OutboundStatuses.Signed;
                query.PendingFinance = 1;
                break;
            case QueueSignedIndex:
                query.Status = OutboundStatuses.Signed;
                break;
        }

        try
        {
            var prevCode = SelectedOrder?.Code;
            // 对齐 Web reqOutboundOrders2（GET /outbound/page2），一次分页携带全部单据物料明细
            var page = await _apiClient.GetOutboundOrdersWithMaterialsAsync(query, ct);
            if (ct.IsCancellationRequested) return;

            Orders.Clear();
            foreach (var item in page.List)
            {
                Orders.Add(new OutboundOrderRowVm(item, ShowPriceColumn, _voucherPermissions, _apiClient));
            }

            TotalCount = page.Total;
            JumpPageText = CurrentPage.ToString();
            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(PageSummary));
            OnPropertyChanged(nameof(IsEmpty));
            SummaryText = Orders.Count == 0
                ? "当前视图暂无出库单。"
                : $"已加载 {Orders.Count} 张出库纸单（共 {TotalCount} 张）";

            SelectedOrder = Orders.FirstOrDefault(x => string.Equals(x.Code, prevCode, StringComparison.OrdinalIgnoreCase))
                            ?? Orders.FirstOrDefault();

            PageReloaded?.Invoke();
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
                OnPropertyChanged(nameof(IsEmpty));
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

        // /outbound/page2 已随分页返回完整物料明细，直接复用避免冗余请求
        if (order.Materials is { Count: > 0 })
        {
            foreach (var m in OutboundDomainHelper.SortedMaterials(order))
            {
                SelectedMaterials.Add(m);
            }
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
