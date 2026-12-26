using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Modules.Common;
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

public sealed record InboundVoucherPermissions(
    bool CanViewPrice,
    bool CanEdit,
    bool CanFinanceApprove,
    bool CanReviseOrCorrect,
    bool CanLock,
    bool CanDelete,
    bool CanViewRecord,
    bool HasClipboard)
{
    public static readonly InboundVoucherPermissions Default = new(true, false, false, false, false, false, false, false);
}

public sealed class InboundMaterialDisplayRow
{
    public int Index { get; }
    public string Model { get; }
    public string Name { get; }
    public string Specification { get; }
    public string QuantityText { get; }
    public string Unit { get; }
    public bool CanViewPrice { get; }
    public bool IsPendingFinance { get; }
    public bool IsUnpriced { get; }
    public string PriceText { get; }
    public string TaxModeText { get; }
    public VoucherBadgeVm TaxModeChip { get; }
    public bool ShowTaxChip => CanViewPrice && !IsPendingFinance;
    public string SubtotalText { get; }
    public bool IsEvenRow { get; }

    public InboundMaterialDisplayRow(
        InboundMaterialItem item,
        bool canViewPrice,
        bool isPendingFinance = false,
        bool isLegacyProduction = false,
        int rowPosition = 0)
    {
        var qty = item.EffectiveQuantity;
        Index = item.Index > 0 ? item.Index : rowPosition + 1;
        Model = string.IsNullOrWhiteSpace(item.Model) ? "-" : item.Model;
        Name = string.IsNullOrWhiteSpace(item.Name) ? "-" : item.Name;
        Specification = string.IsNullOrWhiteSpace(item.Specification) ? "-" : item.Specification;
        QuantityText = OutboundDomainHelper.FormatQty(qty);
        Unit = string.IsNullOrWhiteSpace(item.Unit) ? "-" : item.Unit;

        CanViewPrice = canViewPrice;
        IsPendingFinance = isPendingFinance;
        IsUnpriced = canViewPrice && !isPendingFinance && !isLegacyProduction && item.Price <= 0m;
        PriceText = !canViewPrice
            ? string.Empty
            : (isPendingFinance ? "待核价" : OutboundDomainHelper.FormatUnitPrice(item.Price));

        var isExcluded = TaxModes.Normalize(item.TaxMode) == TaxModes.Excluded;
        TaxModeText = canViewPrice ? TaxModes.Label(item.TaxMode) : string.Empty;
        TaxModeChip = VoucherVisualHelper.PaperChip(TaxModes.Label(item.TaxMode), isExcluded ? "muted" : "blue");
        SubtotalText = !canViewPrice
            ? string.Empty
            : (isPendingFinance ? "—" : OutboundDomainHelper.FormatMoney3(qty * item.Price));
        IsEvenRow = rowPosition % 2 == 1;
    }
}

public sealed class InboundReceiptRowVm
{
    private readonly InboundVoucherPermissions _perms;
    private BitmapSource? _qrBitmap;

    public InboundReceiptItem Item { get; }
    public bool CanViewPrice { get; }

    public string Id => Item.Id;
    public string Code => Item.Code;
    public bool HasCode => !string.IsNullOrWhiteSpace(Item.Code);
    public string SerialCodeText => $"No. {Item.Code}";
    public string Type => Item.Type;
    public string Status => Item.Status;
    public string PartnerLabel => InboundDomainHelper.GetPartnerLabel(Item);
    public string PartnerName => string.IsNullOrWhiteSpace(Item.PartnerDisplayName) || Item.PartnerDisplayName == "-" ? "—" : Item.PartnerDisplayName;
    public string OperatingEntityName => string.IsNullOrWhiteSpace(Item.OperatingEntityDisplayName) || Item.OperatingEntityDisplayName == "-" ? "—" : Item.OperatingEntityDisplayName;
    public string CarrierNameDisplay => string.IsNullOrWhiteSpace(Item.CarrierName) ? "—" : Item.CarrierName;
    public string CostDisplay => $"¥{OutboundDomainHelper.FormatMoney3(Item.CarrierCost)} / ¥{OutboundDomainHelper.FormatMoney3(Item.OtherCost)}";
    public string ReceivingDateText => BeijingTime.FormatDate(Item.ReceivingDate > 0 ? Item.ReceivingDate : Item.CreatedAt);
    public bool IsPendingFinance => InboundDomainHelper.IsPendingFinance(Item);
    public bool IsLocked => InboundDomainHelper.IsLocked(Item);
    public bool IsLegacyProduction => InboundDomainHelper.IsLegacyProduction(Item);
    public bool HasUnpriced => CanViewPrice && InboundDomainHelper.HasUnpricedMaterial(Item);
    public string FinanceStatusSimpleText => IsPendingFinance ? "待财务核价" : "已核验入账";
    public string FinanceBadgeText => InboundDomainHelper.StatusBadgeText(Item, CanViewPrice);
    public string AmountText => CanViewPrice ? OutboundDomainHelper.FormatMoney3(Item.TotalAmount) : "—";
    public string TotalAmountCurrencyText => !CanViewPrice
        ? "—"
        : (IsPendingFinance ? "待核价" : $"¥{OutboundDomainHelper.FormatMoney3(Item.TotalAmount)}");
    public bool IsNegativeTotal => CanViewPrice && !IsPendingFinance && Item.TotalAmount < 0m;
    public bool ShowChineseUpper => CanViewPrice && !IsPendingFinance;
    public bool ShowPendingTotalHint => CanViewPrice && IsPendingFinance;
    public string ChineseUpperText => $"人民币{MoneyPrecision.ToChineseUpper(Item.TotalAmount)}";
    public string TaxableAmountText => CanViewPrice ? OutboundDomainHelper.FormatMoney3(Item.TaxableAmount) : "—";
    public string ProgressBadge => InboundDomainHelper.BuildProgressSummary(Item, CanViewPrice);

    public string VoucherSubtitle => InboundDomainHelper.GetVoucherSubtitle(Item, CanViewPrice);
    public string StampText { get; }
    public Brush StampBrush { get; }
    public string VerticalStubText { get; }

    public string AnnexCountSummaryText => Item.Annex is { Count: > 0 } ? $"{Item.Annex.Count} 张" : "无";
    public string LockedSuffixText => IsLocked
        ? $"（已锁定：{string.Join("、", Item.LockFlags.Select(OutboundDomainHelper.LockFlagLabel))}）"
        : string.Empty;
    public bool HasLockedSuffix => !string.IsNullOrEmpty(LockedSuffixText);

    public string RemarkDisplay => string.IsNullOrWhiteSpace(Item.Remark) ? "无" : Item.Remark;
    public string RejectReason => Item.RejectReason;
    public bool HasRejectReason => !string.IsNullOrWhiteSpace(Item.RejectReason);
    public string CreatorNameDisplay => string.IsNullOrWhiteSpace(Item.CreatorName) ? "—" : Item.CreatorName;
    public string CreatedAtDisplay => Item.CreatedAt > 0 ? BeijingTime.FormatDateTime(Item.CreatedAt) : "—";
    public string ApprovedByDisplay => string.IsNullOrWhiteSpace(Item.ApprovedBy)
        ? "—"
        : (Item.ApprovedAt > 0
            ? $"{Item.ApprovedBy}（{BeijingTime.FormatDateTime(Item.ApprovedAt)}）"
            : Item.ApprovedBy);

    public IReadOnlyList<VoucherBadgeVm> ToolbarFlags { get; }
    public IReadOnlyList<VoucherBadgeVm> MastheadChips { get; }
    public IReadOnlyList<InboundMaterialDisplayRow> MaterialRows { get; }
    public bool HasMaterials => MaterialRows.Count > 0;
    public string MaterialCountText => $"共 {MaterialRows.Count} 项";
    public string TotalQuantityText { get; }
    public IReadOnlyList<VoucherAnnexThumbVm> AnnexThumbs { get; }
    public bool HasAnnex => AnnexThumbs.Count > 0;
    public string AnnexHeading => $"送货单 / 回单附件（{AnnexThumbs.Count} 张，点击查看大图）";

    public BitmapSource? QrBitmap => _qrBitmap ??= VoucherVisualHelper.GetOrCreateQrBitmap(Item.Code);

    // 纸单顶部逐单精准互斥操作按钮（1:1 对齐 web/src/views/inbound/receipt/index.vue）
    public bool ShowCopyCodeButton => HasCode && _perms.HasClipboard;
    public bool ShowEditButton => _perms.CanEdit && IsPendingFinance && !IsLocked;
    public bool ShowFinanceApproveButton => _perms.CanFinanceApprove && IsPendingFinance && !IsLegacyProduction;
    public bool ShowReviseButton => _perms.CanReviseOrCorrect && !IsPendingFinance && !IsLegacyProduction && !IsLocked;
    public bool ShowCorrectButton => _perms.CanReviseOrCorrect && !IsPendingFinance && !IsLegacyProduction && !Item.HasLegacyRecords && !IsLocked;
    public bool ShowLockButton => _perms.CanLock && !IsLocked;
    public bool ShowUnlockButton => _perms.CanLock && IsLocked;
    public bool ShowRecordButton => _perms.CanViewRecord && Item.HasLegacyRecords;
    public bool ShowDeleteButton => _perms.CanDelete && !IsLocked && !Item.HasLegacyRecords;

    public InboundReceiptRowVm(
        InboundReceiptItem item,
        bool canViewPrice,
        InboundVoucherPermissions? perms = null,
        IWmsApiClient? apiClient = null)
    {
        Item = item;
        CanViewPrice = canViewPrice;
        _perms = perms ?? InboundVoucherPermissions.Default with { CanViewPrice = canViewPrice };

        var (stampText, stampTone) = InboundDomainHelper.GetStampInfo(item, canViewPrice);
        StampText = stampText;
        StampBrush = VoucherVisualHelper.StampBrush(stampTone);
        VerticalStubText = VoucherVisualHelper.ToVerticalStub(
            canViewPrice ? "黄联 · 仓库入库 / 财务核验凭证" : "黄联 · 仓库验收 / 财务待核凭证");

        var flags = new List<VoucherBadgeVm>();
        if (!string.IsNullOrWhiteSpace(item.RejectReason))
        {
            flags.Add(VoucherVisualHelper.DangerSolidTag($"已退回待改：{item.RejectReason}"));
        }
        if (HasUnpriced)
        {
            flags.Add(VoucherVisualHelper.DangerPlainTag($"含未定价物料（{InboundDomainHelper.GetUnpricedCount(item)} 项）"));
        }
        if (IsLocked)
        {
            foreach (var f in item.LockFlags)
            {
                flags.Add(VoucherVisualHelper.WarningPlainTag(OutboundDomainHelper.LockFlagLabel(f)));
            }
        }
        if (item.HasLegacyRecords)
        {
            flags.Add(VoucherVisualHelper.InfoPlainTag("历史分批旧单"));
        }
        ToolbarFlags = flags;

        var chips = new List<VoucherBadgeVm>
        {
            VoucherVisualHelper.PaperChip(
                string.IsNullOrWhiteSpace(item.Type) ? "入库单" : item.Type,
                InboundDomainHelper.IsReturnType(item.Type) ? "red" : "blue")
        };
        if (canViewPrice && !IsPendingFinance)
        {
            var isExcluded = TaxModes.Normalize(item.TaxMode) == TaxModes.Excluded;
            chips.Add(VoucherVisualHelper.PaperChip(TaxModes.Label(item.TaxMode), isExcluded ? "muted" : "blue"));
            if (!string.IsNullOrWhiteSpace(item.LedgerStatus))
            {
                chips.Add(VoucherVisualHelper.PaperChip(
                    InboundDomainHelper.LedgerStatusLabel(item.LedgerStatus),
                    InboundDomainHelper.GetLedgerTone(item.LedgerStatus)));
            }
        }
        MastheadChips = chips;

        var sorted = InboundDomainHelper.SortedMaterials(item);
        var matRows = new List<InboundMaterialDisplayRow>(sorted.Count);
        for (var i = 0; i < sorted.Count; i++)
        {
            matRows.Add(new InboundMaterialDisplayRow(sorted[i], canViewPrice, IsPendingFinance, IsLegacyProduction, i));
        }
        MaterialRows = matRows;
        TotalQuantityText = OutboundDomainHelper.FormatQty(InboundDomainHelper.SumQuantity(sorted));
        AnnexThumbs = VoucherVisualHelper.BuildAnnexThumbs(apiClient, item.Annex, item.Code);
    }
}

/// <summary>
/// 入库单管理页（/inbound/receipt）ViewModel（1:1 对齐 web/src/views/inbound/receipt/index.vue 经典黄底蓝线纸单流）。
/// 严格执行价格权限隔离：无价格权限的仓管人员列表、纸单明细、历史批次均不可见单价与金额。
/// </summary>
public sealed partial class InboundListViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService? _clipboard;
    private readonly Action<string, bool> _onNotify;
    private readonly InboundVoucherPermissions _voucherPermissions;

    private CancellationTokenSource? _loadCts;
    private int _listSeq;
    private bool _initialized;

    public event Action? PageReloaded;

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
    [ObservableProperty] private bool _isAdvancedFilterOpen = true;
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
    public bool HasPendingFinanceBadge => PendingFinanceCount > 0;
    public string PendingFinanceTabLabel => PendingFinanceCount > 0 ? $"待财务核价 ({PendingFinanceCount})" : "待财务核价";
    public bool ShowPriceStatusFilter => CanViewPrice && !IsTabPendingFinance;
    public string FilterToggleText => IsAdvancedFilterOpen ? "收起筛选" : "更多筛选";
    public bool IsEmpty => !IsLoading && Receipts.Count == 0;

    // 快捷筛选选中态（对齐 Web search-quick-row）
    public bool IsTypeAll => string.IsNullOrWhiteSpace(SelectedType) || SelectedType == "全部";
    public bool IsTypePurchase => SelectedType == InboundTypes.Purchase;
    public bool IsTypeOutsourcing => SelectedType == InboundTypes.Outsourcing;
    public bool IsTypeReturn => SelectedType == InboundTypes.Return;
    public bool IsTypeProduction => SelectedType == InboundTypes.Production;

    public bool IsPriceAll => string.IsNullOrWhiteSpace(SelectedPriceStatus?.Value);
    public bool IsPriceUnpriced => SelectedPriceStatus?.Value == "has_unpriced";
    public bool IsPriceFullyPriced => SelectedPriceStatus?.Value == "fully_priced";

    public int TotalPages => Math.Max(1, (int)((Total + PageSize - 1) / PageSize));
    public string PageSummary => $"第 {Page} / {TotalPages} 页";
    public string SummaryText => IsLoading
        ? "正在加载入库纸单列表……"
        : $"共 {Total} 张入库单（当前页 {Receipts.Count} 张）";

    private InboundReceiptItem? Current => SelectedRow?.Item;
    public bool HasSelectedReceipt => Current is not null;

    // 兼容已有选中态断言与命令属性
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

        _voucherPermissions = new InboundVoucherPermissions(
            CanViewPrice,
            CanEdit,
            CanFinanceApprove,
            CanReviseOrCorrect,
            CanLock,
            CanDelete,
            CanViewRecord,
            clipboard is not null);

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

    public async Task ChangePageAsync(int page, int pageSize)
    {
        Page = Math.Max(1, page);
        PageSize = Math.Clamp(pageSize, 5, 100);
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
    {
        OnPropertyChanged(nameof(PendingFinanceTabLabel));
        OnPropertyChanged(nameof(HasPendingFinanceBadge));
    }

    partial void OnIsAdvancedFilterOpenChanged(bool value)
        => OnPropertyChanged(nameof(FilterToggleText));

    partial void OnIsLoadingChanged(bool value)
        => OnPropertyChanged(nameof(IsEmpty));

    partial void OnSelectedTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsTypeAll));
        OnPropertyChanged(nameof(IsTypePurchase));
        OnPropertyChanged(nameof(IsTypeOutsourcing));
        OnPropertyChanged(nameof(IsTypeReturn));
        OnPropertyChanged(nameof(IsTypeProduction));
    }

    partial void OnSelectedPriceStatusChanged(InboundPriceStatusOption value)
    {
        OnPropertyChanged(nameof(IsPriceAll));
        OnPropertyChanged(nameof(IsPriceUnpriced));
        OnPropertyChanged(nameof(IsPriceFullyPriced));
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
        var sorted = InboundDomainHelper.SortedMaterials(Current);
        for (var i = 0; i < sorted.Count; i++)
        {
            SelectedMaterials.Add(new InboundMaterialDisplayRow(
                sorted[i],
                CanViewPrice,
                InboundDomainHelper.IsPendingFinance(Current),
                InboundDomainHelper.IsLegacyProduction(Current),
                i));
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
    private async Task SelectTypeAsync(string? type)
    {
        SelectedType = string.IsNullOrWhiteSpace(type) ? "全部" : type;
        Page = 1;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task SelectPriceStatusAsync(string? value)
    {
        var key = value ?? string.Empty;
        SelectedPriceStatus = PriceStatusOptions.FirstOrDefault(x => x.Value == key) ?? PriceStatusOptions[0];
        Page = 1;
        await LoadPageAsync();
    }

    [RelayCommand]
    private void ToggleAdvancedFilter() => IsAdvancedFilterOpen = !IsAdvancedFilterOpen;

    [RelayCommand]
    private async Task ScanLookupAsync()
    {
        var code = !string.IsNullOrWhiteSpace(FilterCode)
            ? FilterCode.Trim()
            : (ScanCode?.Trim() ?? string.Empty);
        ScanCode = code;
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
                Type = IsTypeAll ? null : SelectedType,
                FinanceStatus = ActiveTab switch
                {
                    InboundQueueTab.PendingFinance => InboundFinanceStatuses.PendingReview,
                    InboundQueueTab.Approved => InboundFinanceStatuses.Approved,
                    _ => null
                },
                PendingFinance = ActiveTab == InboundQueueTab.PendingFinance ? 1 : 0,
                PriceStatus = ShowPriceStatusFilter && !string.IsNullOrWhiteSpace(SelectedPriceStatus?.Value) ? SelectedPriceStatus.Value : null,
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
                Receipts.Add(new InboundReceiptRowVm(item, CanViewPrice, _voucherPermissions, _apiClient));
            }

            SelectedRow = !string.IsNullOrEmpty(prevSelectedId)
                ? Receipts.FirstOrDefault(r => string.Equals(r.Id, prevSelectedId, StringComparison.Ordinal)) ?? Receipts.FirstOrDefault()
                : Receipts.FirstOrDefault();

            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(PageSummary));
            OnPropertyChanged(nameof(SummaryText));
            OnPropertyChanged(nameof(IsEmpty));
            PageReloaded?.Invoke();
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
                OnPropertyChanged(nameof(IsEmpty));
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

    // ─── 业务操作命令（逐单纸单工具栏直接绑定 + 兼容 SelectedRow 兜底） ───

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
    public async Task EditReceiptAsync(InboundReceiptRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.ShowEditButton) return;
        if (_dialogs.ShowInboundQuickDialog(target.Item, out _))
        {
            _onNotify($"入库单 {target.Code} 修改成功", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public Task EditSelectedAsync() => EditReceiptAsync(SelectedRow);

    [RelayCommand]
    public async Task FinanceApproveReceiptAsync(InboundReceiptRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.ShowFinanceApproveButton) return;
        if (_dialogs.ShowInboundFinanceApproveDialog(target.Item))
        {
            _onNotify($"入库单 {target.Code} 核价操作已完成", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public Task FinanceApproveSelectedAsync() => FinanceApproveReceiptAsync(SelectedRow);

    [RelayCommand]
    public async Task ReviseReceiptAsync(InboundReceiptRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.ShowReviseButton) return;
        if (_dialogs.ShowInboundReviseDialog(target.Item))
        {
            _onNotify($"入库单 {target.Code} 调价已保存", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public Task ReviseSelectedAsync() => ReviseReceiptAsync(SelectedRow);

    [RelayCommand]
    public async Task CorrectReceiptAsync(InboundReceiptRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.ShowCorrectButton) return;
        if (_dialogs.ShowInboundCorrectDialog(target.Item))
        {
            _onNotify($"入库单 {target.Code} 原单修正已完成", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public Task CorrectSelectedAsync() => CorrectReceiptAsync(SelectedRow);

    [RelayCommand]
    public async Task LockReceiptAsync(InboundReceiptRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.ShowLockButton) return;
        if (_dialogs.ShowDocumentLockDialog("入库单", [target.Id], [target.Code], isUnlock: false, _apiClient.LockInboundReceiptsAsync))
        {
            _onNotify($"入库单 {target.Code} 已锁定", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public Task LockSelectedAsync() => LockReceiptAsync(SelectedRow);

    [RelayCommand]
    public async Task UnlockReceiptAsync(InboundReceiptRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.ShowUnlockButton) return;
        if (_dialogs.ShowDocumentLockDialog("入库单", [target.Id], [target.Code], isUnlock: true, _apiClient.LockInboundReceiptsAsync))
        {
            _onNotify($"入库单 {target.Code} 已解锁", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public Task UnlockSelectedAsync() => UnlockReceiptAsync(SelectedRow);

    [RelayCommand]
    public void ViewRecordReceipt(InboundReceiptRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.ShowRecordButton) return;
        _dialogs.ShowInboundRecordDialog(target.Item, CanViewPrice);
    }

    [RelayCommand]
    public void ViewRecordSelected() => ViewRecordReceipt(SelectedRow);

    [RelayCommand]
    public async Task DeleteReceiptAsync(InboundReceiptRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.ShowDeleteButton) return;
        if (_dialogs.ShowInboundRemoveDialog(target.Item))
        {
            _onNotify($"入库单 {target.Code} 已删除", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public Task DeleteSelectedAsync() => DeleteReceiptAsync(SelectedRow);

    [RelayCommand]
    public void ShowReceiptQrCode(InboundReceiptRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.HasCode) return;
        var meta = $"{(InboundDomainHelper.IsReturnType(target.Type) ? "客户" : "供应商")}：{target.PartnerName}    类型：{target.Type}";
        _dialogs.ShowDocumentQrCode("入库单号二维码", target.Code, meta);
    }

    [RelayCommand]
    public void ShowQrCode() => ShowReceiptQrCode(SelectedRow);

    [RelayCommand]
    public void CopyReceiptCode(InboundReceiptRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.HasCode || _clipboard is null) return;
        _clipboard.SetText(target.Code);
        _onNotify($"已复制入库单号 {target.Code}", false);
    }

    [RelayCommand]
    public void CopyCode() => CopyReceiptCode(SelectedRow);

    [RelayCommand]
    public void ViewAttachments()
    {
        if (!CanViewAttachments || Current is null) return;
        _dialogs.ShowAttachments($"入库单附件 · {Current.Code}", Current.Annex);
    }

    [RelayCommand]
    public async Task PreviewAnnexAsync(VoucherAnnexThumbVm? thumb)
    {
        if (thumb is null) return;
        if (thumb.IsImageFile)
        {
            _dialogs.ShowAttachments($"入库单附件 · {thumb.DocumentCode}", thumb.AllAnnexes, thumb.Index);
            return;
        }
        await _dialogs.OpenAttachmentAsync(thumb.Key, thumb.AllAnnexes);
    }

    public void Dispose()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
    }
}
