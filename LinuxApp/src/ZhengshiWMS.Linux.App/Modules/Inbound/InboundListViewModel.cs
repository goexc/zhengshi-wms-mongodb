using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Outbound;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;
using ZhengshiWMS.Linux.Infrastructure.Printing;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public sealed record InboundPriceStatusOption(string Value, string Label);

public sealed record InboundVoucherPermissions(
    bool CanViewPrice,
    bool CanEdit,
    bool CanFinanceApprove,
    bool CanReviseOrCorrect,
    bool CanLock,
    bool CanDelete,
    bool CanViewRecord);

public sealed class InboundMaterialDisplayRow
{
    public int DisplayIndex { get; }
    public string Name { get; }
    public string Model { get; }
    public string Specification { get; }
    public string Unit { get; }
    public string QuantityText { get; }
    public bool CanViewPrice { get; }
    public bool IsPendingFinance { get; }
    public bool IsUnpriced { get; }
    public string PriceText { get; }
    public string TaxModeText { get; }
    public string SubtotalText { get; }
    public bool IsEvenRow { get; }

    public InboundMaterialDisplayRow(
        InboundMaterialItem item,
        bool canViewPrice,
        bool isPendingFinance,
        bool isLegacyProduction,
        int rowPos)
    {
        var qty = item.EffectiveQuantity;
        DisplayIndex = item.Index > 0 ? item.Index : rowPos + 1;
        Name = string.IsNullOrWhiteSpace(item.Name) ? "-" : item.Name;
        Model = string.IsNullOrWhiteSpace(item.Model) ? "-" : item.Model;
        Specification = string.IsNullOrWhiteSpace(item.Specification) ? "-" : item.Specification;
        Unit = string.IsNullOrWhiteSpace(item.Unit) ? "-" : item.Unit;
        QuantityText = OutboundDomainHelper.FormatQty(qty);

        CanViewPrice = canViewPrice;
        IsPendingFinance = isPendingFinance;
        IsUnpriced = canViewPrice && !isPendingFinance && !isLegacyProduction && item.Price <= 0m;
        PriceText = !canViewPrice
            ? string.Empty
            : (isPendingFinance ? "待核价" : OutboundDomainHelper.FormatUnitPrice(item.Price));
        TaxModeText = canViewPrice && !isPendingFinance ? TaxModes.Label(item.TaxMode) : string.Empty;
        SubtotalText = !canViewPrice
            ? string.Empty
            : (isPendingFinance ? "—" : OutboundDomainHelper.FormatMoney3(qty * item.Price));
        IsEvenRow = rowPos % 2 == 1;
    }
}

public sealed class InboundReceiptRowVm : IDisposable
{
    private readonly InboundVoucherPermissions _perms;
    private Bitmap? _qrBitmap;

    public InboundReceiptItem Item { get; }
    public bool CanViewPrice { get; }

    public string Id => Item.Id;
    public string Code => Item.Code;
    public bool HasCode => !string.IsNullOrWhiteSpace(Item.Code);
    public string SerialCodeText => $"No. {Item.Code}";
    public string Type => Item.Type;
    public string PartnerLabel => InboundDomainHelper.GetPartnerLabel(Item);
    public string PartnerName => string.IsNullOrWhiteSpace(Item.PartnerDisplayName) || Item.PartnerDisplayName == "-" ? "—" : Item.PartnerDisplayName;
    public string PartnerLine => $"{PartnerLabel}{PartnerName}";
    public string OperatingEntityDisplayName => string.IsNullOrWhiteSpace(Item.OperatingEntityDisplayName) || Item.OperatingEntityDisplayName == "-" ? "—" : Item.OperatingEntityDisplayName;
    public string CarrierName => string.IsNullOrWhiteSpace(Item.CarrierName) ? "—" : Item.CarrierName;
    public string ReceivingDateText => BeijingTime.FormatDate(Item.ReceivingDate > 0 ? Item.ReceivingDate : Item.CreatedAt);
    public string CostDisplay => CanViewPrice
        ? $"运/杂：¥{OutboundDomainHelper.FormatMoney3(Item.CarrierCost)} / ¥{OutboundDomainHelper.FormatMoney3(Item.OtherCost)}"
        : string.Empty;

    public bool IsPendingFinance => InboundDomainHelper.IsPendingFinance(Item);
    public bool IsLocked => InboundDomainHelper.IsLocked(Item);
    public bool IsLegacyProduction => InboundDomainHelper.IsLegacyProduction(Item);
    public bool HasUnpriced => CanViewPrice && InboundDomainHelper.HasUnpricedMaterial(Item);

    public string VoucherSubtitle => InboundDomainHelper.GetVoucherSubtitle(Item, CanViewPrice);
    public string StampText { get; }
    public IBrush StampBrush { get; }
    public string TotalAmountCurrencyText => !CanViewPrice
        ? "—"
        : (IsPendingFinance ? "待财务核价" : $"¥{OutboundDomainHelper.FormatMoney3(Item.TotalAmount)}");
    public string ChineseUpperText => CanViewPrice && !IsPendingFinance
        ? $"人民币{MoneyPrecision.ToChineseUpper(Item.TotalAmount)}"
        : (CanViewPrice ? "待财务核验后自动计算金额与开票池" : string.Empty);

    public string RemarkDisplay => string.IsNullOrWhiteSpace(Item.Remark) ? "无" : Item.Remark;
    public string CreatorNameDisplay => string.IsNullOrWhiteSpace(Item.CreatorName) ? "—" : Item.CreatorName;
    public string ApprovedByDisplay => string.IsNullOrWhiteSpace(Item.ApprovedBy)
        ? "—"
        : (Item.ApprovedAt > 0 ? $"{Item.ApprovedBy}（{BeijingTime.FormatDateTime(Item.ApprovedAt)}）" : Item.ApprovedBy);

    public IReadOnlyList<VoucherBadgeVm> ToolbarFlags { get; }
    public IReadOnlyList<VoucherBadgeVm> MastheadChips { get; }
    public IReadOnlyList<InboundMaterialDisplayRow> MaterialRows { get; }
    public string MaterialCountText => $"共 {MaterialRows.Count} 项";
    public string TotalQuantityText { get; }
    public IReadOnlyList<VoucherAnnexItemVm> AnnexItems { get; }
    public bool HasAnnex => AnnexItems.Count > 0;
    public string AnnexHeading => $"送货单 / 回单附件（{AnnexItems.Count} 份，点击查看）";

    public Bitmap? QrBitmap
    {
        get
        {
            if (_qrBitmap is not null || string.IsNullOrWhiteSpace(Item.Code)) return _qrBitmap;
            var png = LinuxQrCodeHelper.EncodeOrderQrPng(Item.Code, pixelsPerModule: 5);
            if (png.Length > 0)
            {
                using var ms = new MemoryStream(png);
                _qrBitmap = new Bitmap(ms);
            }
            return _qrBitmap;
        }
    }

    // 纸单顶部逐单精准互斥操作按钮（1:1 对齐 Web 与 WindowsApp）
    public bool ShowCopyCodeButton => HasCode;
    public bool ShowEditButton => _perms.CanEdit && IsPendingFinance && !IsLocked;
    public bool ShowFinanceApproveButton => _perms.CanFinanceApprove && IsPendingFinance && !IsLegacyProduction;
    public bool ShowReviseButton => _perms.CanReviseOrCorrect && !IsPendingFinance && !IsLegacyProduction && !IsLocked;
    public bool ShowCorrectButton => _perms.CanReviseOrCorrect && !IsPendingFinance && !IsLegacyProduction && !Item.HasLegacyRecords && !IsLocked;
    public bool ShowLockButton => _perms.CanLock && !IsLocked;
    public bool ShowUnlockButton => _perms.CanLock && IsLocked;
    public bool ShowRecordButton => _perms.CanViewRecord && Item.HasLegacyRecords;
    public bool ShowDeleteButton => _perms.CanDelete && !IsLocked && !Item.HasLegacyRecords;

    public InboundReceiptRowVm(InboundReceiptItem item, InboundVoucherPermissions perms)
    {
        Item = item;
        _perms = perms;
        CanViewPrice = perms.CanViewPrice;

        var (stampText, stampTone) = InboundDomainHelper.GetStampInfo(item, CanViewPrice);
        StampText = stampText;
        StampBrush = stampTone switch
        {
            "verified" => new SolidColorBrush(Color.Parse("#0F766E")),
            "pending" or "review" => new SolidColorBrush(Color.Parse("#B45309")),
            "rejected" => new SolidColorBrush(Color.Parse("#B91C1C")),
            _ => new SolidColorBrush(Color.Parse("#1D4ED8"))
        };

        var flags = new List<VoucherBadgeVm>();
        if (!string.IsNullOrWhiteSpace(item.RejectReason))
        {
            flags.Add(new VoucherBadgeVm($"退回原因：{item.RejectReason}", new SolidColorBrush(Color.Parse("#B91C1C")), Brushes.White, new SolidColorBrush(Color.Parse("#B91C1C"))));
        }
        if (HasUnpriced)
        {
            flags.Add(new VoucherBadgeVm($"含未定价 ({InboundDomainHelper.GetUnpricedCount(item)}项)", new SolidColorBrush(Color.Parse("#FEF2F2")), new SolidColorBrush(Color.Parse("#B91C1C")), new SolidColorBrush(Color.Parse("#FCA5A5"))));
        }
        if (IsLocked)
        {
            foreach (var f in item.LockFlags)
            {
                flags.Add(new VoucherBadgeVm(OutboundDomainHelper.LockFlagLabel(f), new SolidColorBrush(Color.Parse("#FFFBEB")), new SolidColorBrush(Color.Parse("#B45309")), new SolidColorBrush(Color.Parse("#FCD34D"))));
            }
        }
        if (item.HasLegacyRecords)
        {
            flags.Add(new VoucherBadgeVm("历史分批旧单", new SolidColorBrush(Color.Parse("#EFF6FF")), new SolidColorBrush(Color.Parse("#1D4ED8")), new SolidColorBrush(Color.Parse("#BFDBFE"))));
        }
        ToolbarFlags = flags;

        var isRet = InboundDomainHelper.IsReturnType(item.Type);
        var chips = new List<VoucherBadgeVm>
        {
            new(
                string.IsNullOrWhiteSpace(item.Type) ? "入库单" : item.Type,
                new SolidColorBrush(Color.Parse(isRet ? "#FEF2F2" : "#EFF6FF")),
                new SolidColorBrush(Color.Parse(isRet ? "#B91C1C" : "#1D4ED8")),
                new SolidColorBrush(Color.Parse(isRet ? "#FCA5A5" : "#BFDBFE")))
        };
        if (CanViewPrice && !IsPendingFinance)
        {
            chips.Add(new VoucherBadgeVm(TaxModes.Label(item.TaxMode), new SolidColorBrush(Color.Parse("#F3F4F6")), new SolidColorBrush(Color.Parse("#374151")), new SolidColorBrush(Color.Parse("#D1D5DB"))));
            if (!string.IsNullOrWhiteSpace(item.LedgerStatus))
            {
                var tone = InboundDomainHelper.GetLedgerTone(item.LedgerStatus);
                var bg = tone == "green" ? "#ECFDF5" : (tone == "amber" ? "#FFFBEB" : "#F3F4F6");
                var fg = tone == "green" ? "#0F766E" : (tone == "amber" ? "#B45309" : "#374151");
                var bd = tone == "green" ? "#A7F3D0" : (tone == "amber" ? "#FCD34D" : "#D1D5DB");
                chips.Add(new VoucherBadgeVm(InboundDomainHelper.LedgerStatusLabel(item.LedgerStatus), new SolidColorBrush(Color.Parse(bg)), new SolidColorBrush(Color.Parse(fg)), new SolidColorBrush(Color.Parse(bd))));
            }
        }
        MastheadChips = chips;

        var sorted = InboundDomainHelper.SortedMaterials(item);
        var matRows = new List<InboundMaterialDisplayRow>(sorted.Count);
        for (var i = 0; i < sorted.Count; i++)
        {
            matRows.Add(new InboundMaterialDisplayRow(sorted[i], CanViewPrice, IsPendingFinance, IsLegacyProduction, i));
        }
        MaterialRows = matRows;
        TotalQuantityText = OutboundDomainHelper.FormatQty(InboundDomainHelper.SumQuantity(sorted));

        var annexes = new List<VoucherAnnexItemVm>();
        if (item.Annex is { Count: > 0 })
        {
            for (var i = 0; i < item.Annex.Count; i++)
            {
                var k = item.Annex[i];
                var fn = Path.GetFileName(k.Split('?', '#')[0]);
                annexes.Add(new VoucherAnnexItemVm(i, k, string.IsNullOrWhiteSpace(fn) ? $"附件{i + 1}" : fn, item.Annex, item.Code));
            }
        }
        AnnexItems = annexes;
    }

    public void Dispose()
    {
        _qrBitmap?.Dispose();
        _qrBitmap = null;
    }
}

public sealed partial class InboundListViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    public const int QueueAllIndex = 0;
    public const int QueuePendingFinanceIndex = 1;
    public const int QueueApprovedIndex = 2;

    private readonly IWmsApiClient _apiClient;
    private readonly UserSession _session;
    private readonly ILinuxDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private readonly Action<string, bool> _onNotify;
    private readonly InboundVoucherPermissions _voucherPermissions;

    private CancellationTokenSource? _listCts;
    private CancellationTokenSource? _badgesCts;
    private bool _optionsLoaded;

    public ObservableCollection<InboundReceiptRowVm> Receipts { get; } = [];
    public ObservableCollection<SupplierItem> SupplierFilterOptions { get; } = [];
    public ObservableCollection<CustomerItem> CustomerFilterOptions { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityFilterOptions { get; } = [];
    public IReadOnlyList<InboundPriceStatusOption> PriceStatusOptions { get; } =
    [
        new("", "全部定价状态"),
        new("has_unpriced", "含未定价物料"),
        new("fully_priced", "已全部定价")
    ];

    [ObservableProperty] private int _queueIndex = QueueAllIndex;
    [ObservableProperty] private long _pendingFinanceCount;
    [ObservableProperty] private string _filterCode = string.Empty;
    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _selectedType = "全部";
    [ObservableProperty] private InboundPriceStatusOption _selectedPriceStatus;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _startDateText = string.Empty;
    [ObservableProperty] private string _endDateText = string.Empty;

    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isActionBusy;
    [ObservableProperty] private string _summaryText = "正在加载入库纸单……";

    public bool ShowPriceColumn { get; }
    public bool CanQuickInbound { get; }
    public bool CanFastInbound { get; }
    public bool CanFinanceApprove { get; }

    public bool IsQueueAll => QueueIndex == QueueAllIndex;
    public bool IsQueuePendingFinance => QueueIndex == QueuePendingFinanceIndex;
    public bool IsQueueApproved => QueueIndex == QueueApprovedIndex;
    public string PendingFinanceQueueLabel => PendingFinanceCount > 0 ? $"待财务核价 ({PendingFinanceCount})" : "待财务核价";
    public bool ShowPriceStatusFilter => ShowPriceColumn && !IsQueuePendingFinance;

    public bool IsTypeAll => string.IsNullOrWhiteSpace(SelectedType) || SelectedType == "全部";
    public bool IsTypePurchase => SelectedType == InboundTypes.Purchase;
    public bool IsTypeOutsourcing => SelectedType == InboundTypes.Outsourcing;
    public bool IsTypeReturn => SelectedType == InboundTypes.Return;
    public bool IsTypeProduction => SelectedType == InboundTypes.Production;

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling((double)TotalCount / Math.Max(1, PageSize));
    public string PageSummary => $"共 {TotalCount} 张入库单 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;
    public bool IsEmpty => !IsLoading && Receipts.Count == 0;

    public InboundListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        ILinuxDialogService dialogs,
        IClipboardService clipboard,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _session = session;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _onNotify = onNotify;

        var buttons = session.Permissions.Buttons;
        ShowPriceColumn = PermissionChecker.CanViewInboundPrice(buttons);
        CanQuickInbound = PermissionChecker.CanQuickInbound(buttons);
        CanFastInbound = PermissionChecker.CanFastInbound(buttons);
        CanFinanceApprove = PermissionChecker.CanFinanceApproveInbound(buttons);

        _voucherPermissions = new InboundVoucherPermissions(
            CanViewPrice: ShowPriceColumn,
            CanEdit: PermissionChecker.CanEditInbound(buttons),
            CanFinanceApprove: CanFinanceApprove,
            CanReviseOrCorrect: PermissionChecker.CanReviseOrCorrectInbound(buttons),
            CanLock: PermissionChecker.CanLockInbound(buttons),
            CanDelete: PermissionChecker.CanDeleteInbound(buttons),
            CanViewRecord: PermissionChecker.CanViewInboundRecord(buttons));

        _selectedPriceStatus = PriceStatusOptions[0];
    }

    partial void OnQueueIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsQueueAll));
        OnPropertyChanged(nameof(IsQueuePendingFinance));
        OnPropertyChanged(nameof(IsQueueApproved));
        OnPropertyChanged(nameof(ShowPriceStatusFilter));
    }

    partial void OnPendingFinanceCountChanged(long value) => OnPropertyChanged(nameof(PendingFinanceQueueLabel));

    partial void OnSelectedTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsTypeAll));
        OnPropertyChanged(nameof(IsTypePurchase));
        OnPropertyChanged(nameof(IsTypeOutsourcing));
        OnPropertyChanged(nameof(IsTypeReturn));
        OnPropertyChanged(nameof(IsTypeProduction));
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_optionsLoaded)
        {
            _optionsLoaded = true;
            _ = LoadFilterOptionsAsync();
        }
        if (Receipts.Count == 0)
        {
            await LoadReceiptsAsync();
        }
    }

    public Task RefreshPageAsync() => LoadReceiptsAsync();

    [RelayCommand]
    private async Task SwitchQueueAsync(string? idxText)
    {
        if (!int.TryParse(idxText, out var idx)) return;
        QueueIndex = idx;
        CurrentPage = 1;
        await LoadReceiptsAsync();
    }

    [RelayCommand]
    private async Task SelectTypeAsync(string? type)
    {
        SelectedType = string.IsNullOrWhiteSpace(type) ? "全部" : type;
        CurrentPage = 1;
        await LoadReceiptsAsync();
    }

    [RelayCommand]
    private async Task QueryAsync()
    {
        CurrentPage = 1;
        await LoadReceiptsAsync();
    }

    [RelayCommand]
    private async Task ResetFiltersAsync()
    {
        FilterCode = string.Empty;
        FilterModel = string.Empty;
        SelectedType = "全部";
        SelectedPriceStatus = PriceStatusOptions[0];
        SelectedSupplier = SupplierFilterOptions.FirstOrDefault();
        SelectedCustomer = CustomerFilterOptions.FirstOrDefault();
        SelectedOperatingEntity = OperatingEntityFilterOptions.FirstOrDefault();
        StartDateText = string.Empty;
        EndDateText = string.Empty;
        CurrentPage = 1;
        await LoadReceiptsAsync();
    }

    [RelayCommand]
    private Task PreviousPageAsync()
    {
        if (!CanPrevPage) return Task.CompletedTask;
        CurrentPage--;
        return LoadReceiptsAsync();
    }

    [RelayCommand]
    private Task NextPageAsync()
    {
        if (!CanNextPage) return Task.CompletedTask;
        CurrentPage++;
        return LoadReceiptsAsync();
    }

    [RelayCommand]
    private async Task OpenQuickInboundAsync()
    {
        if (!CanQuickInbound || IsActionBusy) return;
        if (await _dialogs.ShowInboundQuickDialogAsync(null))
        {
            _onNotify("无价入库单已登记，进入财务【待核价】队列", false);
            await LoadReceiptsAsync();
        }
    }

    [RelayCommand]
    private async Task OpenFastInboundAsync()
    {
        if (!CanFastInbound || IsActionBusy) return;
        var canEditSup = PermissionChecker.CanEditSupplier(_session.Permissions.Buttons);
        var canEditCus = PermissionChecker.CanEditCustomer(_session.Permissions.Buttons);
        if (await _dialogs.ShowInboundFastDialogAsync(canEditSup, canEditCus))
        {
            _onNotify("极速入库单已核验入账", false);
            await LoadReceiptsAsync();
        }
    }

    [RelayCommand]
    private void CopyCode(InboundReceiptRowVm? row)
    {
        if (row is null || string.IsNullOrWhiteSpace(row.Code)) return;
        _clipboard.SetText(row.Code);
        _onNotify($"已复制入库单号 {row.Code}", false);
    }

    [RelayCommand]
    private async Task EditReceiptAsync(InboundReceiptRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowEditButton) return;
        if (await _dialogs.ShowInboundQuickDialogAsync(row.Item))
        {
            _onNotify($"未核价入库单 {row.Code} 已修改保存", false);
            await LoadReceiptsAsync();
        }
    }

    [RelayCommand]
    private async Task FinanceApproveReceiptAsync(InboundReceiptRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowFinanceApproveButton) return;
        var canEditSup = PermissionChecker.CanEditSupplier(_session.Permissions.Buttons);
        var canEditCus = PermissionChecker.CanEditCustomer(_session.Permissions.Buttons);
        if (await _dialogs.ShowInboundFinanceApproveDialogAsync(row.Item, canEditSup, canEditCus))
        {
            _onNotify($"入库单 {row.Code} 财务核价/退回处理已完成", false);
            await LoadReceiptsAsync();
        }
    }

    [RelayCommand]
    private async Task ReviseReceiptAsync(InboundReceiptRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowReviseButton) return;
        if (await _dialogs.ShowInboundReviseDialogAsync(row.Item))
        {
            _onNotify($"入库单 {row.Code} 调价已保存并重算账务", false);
            await LoadReceiptsAsync();
        }
    }

    [RelayCommand]
    private async Task CorrectReceiptAsync(InboundReceiptRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowCorrectButton) return;
        if (await _dialogs.ShowInboundCorrectDialogAsync(row.Item))
        {
            _onNotify($"入库单 {row.Code} 原单修正已保存", false);
            await LoadReceiptsAsync();
        }
    }

    [RelayCommand]
    private async Task LockReceiptAsync(InboundReceiptRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowLockButton) return;
        if (await _dialogs.ShowDocumentLockDialogAsync(
                "入库单",
                [row.Id],
                [row.Code],
                isUnlock: false,
                submitAction: (req, ct) => _apiClient.LockInboundReceiptsAsync(req, ct)))
        {
            _onNotify($"入库单 {row.Code} 已锁定", false);
            await LoadReceiptsAsync();
        }
    }

    [RelayCommand]
    private async Task UnlockReceiptAsync(InboundReceiptRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowUnlockButton) return;
        if (await _dialogs.ShowDocumentLockDialogAsync(
                "入库单",
                [row.Id],
                [row.Code],
                isUnlock: true,
                submitAction: (req, ct) => _apiClient.LockInboundReceiptsAsync(req, ct)))
        {
            _onNotify($"入库单 {row.Code} 已解锁", false);
            await LoadReceiptsAsync();
        }
    }

    [RelayCommand]
    private Task ViewRecordsAsync(InboundReceiptRowVm? row)
        => row is null || !row.ShowRecordButton
            ? Task.CompletedTask
            : _dialogs.ShowInboundRecordDialogAsync(row.Item, ShowPriceColumn);

    [RelayCommand]
    private async Task DeleteReceiptAsync(InboundReceiptRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowDeleteButton) return;
        if (await _dialogs.ShowInboundRemoveDialogAsync(row.Item))
        {
            _onNotify($"入库单 {row.Code} 已安全删除并冲销相关流水", false);
            await LoadReceiptsAsync();
        }
    }

    [RelayCommand]
    private Task PreviewAnnexAsync(VoucherAnnexItemVm? annex)
        => annex is null ? Task.CompletedTask : _dialogs.ShowAttachmentsAsync($"入库回单附件 · {annex.DocumentCode}", annex.AllKeys, annex.Index);

    private async Task LoadFilterOptionsAsync()
    {
        try
        {
            var sups = await _apiClient.GetSuppliersAsync();
            SupplierFilterOptions.Clear();
            SupplierFilterOptions.Add(new SupplierItem { Id = string.Empty, Name = "全部供应商" });
            foreach (var s in sups) SupplierFilterOptions.Add(s);
            SelectedSupplier = SupplierFilterOptions[0];
        }
        catch { }

        try
        {
            var cuss = await _apiClient.GetCustomersAsync();
            CustomerFilterOptions.Clear();
            CustomerFilterOptions.Add(new CustomerItem { Id = string.Empty, Name = "全部退货客户" });
            foreach (var c in cuss) CustomerFilterOptions.Add(c);
            SelectedCustomer = CustomerFilterOptions[0];
        }
        catch { }

        try
        {
            var ents = await _apiClient.GetOperatingEntityOptionsAsync("all");
            OperatingEntityFilterOptions.Clear();
            OperatingEntityFilterOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部经营主体", ShortName = "全部经营主体" });
            foreach (var e in ents) OperatingEntityFilterOptions.Add(e);
            SelectedOperatingEntity = OperatingEntityFilterOptions[0];
        }
        catch { }
    }

    private async Task LoadReceiptsAsync()
    {
        string? startStr = null;
        string? endStr = null;
        if (!string.IsNullOrWhiteSpace(StartDateText))
        {
            if (!BeijingTime.TryParseDate(StartDateText.Trim(), out var sDate))
            {
                await _dialogs.ShowWarningAsync("开始日期格式不正确", "请使用 YYYY-MM-DD 格式，例如 2026-12-01。");
                return;
            }
            startStr = sDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        if (!string.IsNullOrWhiteSpace(EndDateText))
        {
            if (!BeijingTime.TryParseDate(EndDateText.Trim(), out var eDate))
            {
                await _dialogs.ShowWarningAsync("结束日期格式不正确", "请使用 YYYY-MM-DD 格式，例如 2026-12-31。");
                return;
            }
            endStr = eDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        if (startStr is not null && endStr is not null && string.CompareOrdinal(startStr, endStr) > 0)
        {
            await _dialogs.ShowWarningAsync("日期范围无效", "开始日期不能晚于结束日期。");
            return;
        }

        _listCts?.Cancel();
        _listCts?.Dispose();
        _listCts = new CancellationTokenSource();
        var ct = _listCts.Token;

        IsLoading = true;
        OnPropertyChanged(nameof(CanPrevPage));
        OnPropertyChanged(nameof(CanNextPage));
        SummaryText = "正在查询线上入库纸单……";

        var query = new InboundReceiptsQuery
        {
            Page = CurrentPage,
            Size = PageSize,
            Code = string.IsNullOrWhiteSpace(FilterCode) ? null : FilterCode.Trim(),
            Model = string.IsNullOrWhiteSpace(FilterModel) ? null : FilterModel.Trim(),
            Type = IsTypeAll ? null : SelectedType,
            PriceStatus = ShowPriceStatusFilter && !string.IsNullOrWhiteSpace(SelectedPriceStatus?.Value) ? SelectedPriceStatus.Value : null,
            SupplierId = string.IsNullOrWhiteSpace(SelectedSupplier?.Id) ? null : SelectedSupplier.Id,
            CustomerId = string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? null : SelectedCustomer.Id,
            OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
            StartTime = startStr,
            EndTime = endStr
        };

        switch (QueueIndex)
        {
            case QueuePendingFinanceIndex:
                query.PendingFinance = 1;
                break;
            case QueueApprovedIndex:
                query.FinanceStatus = InboundFinanceStatuses.Approved;
                break;
        }

        try
        {
            var page = await _apiClient.GetInboundReceiptsAsync(query, ct);
            if (ct.IsCancellationRequested) return;

            ClearReceipts();
            foreach (var item in page.List ?? [])
            {
                Receipts.Add(new InboundReceiptRowVm(item, _voucherPermissions));
            }
            TotalCount = page.Total;
            SummaryText = Receipts.Count == 0
                ? "当前筛选条件下暂无入库单。"
                : $"已加载 {Receipts.Count} 张入库黄联纸单（共 {TotalCount} 张）";
            _ = RefreshBadgesAsync();
        }
        catch (OperationCanceledException)
        {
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
                OnPropertyChanged(nameof(TotalPages));
                OnPropertyChanged(nameof(PageSummary));
                OnPropertyChanged(nameof(CanPrevPage));
                OnPropertyChanged(nameof(CanNextPage));
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    private async Task RefreshBadgesAsync()
    {
        _badgesCts?.Cancel();
        _badgesCts?.Dispose();
        _badgesCts = new CancellationTokenSource();
        var ct = _badgesCts.Token;

        try
        {
            var finPage = await _apiClient.GetInboundReceiptsAsync(new InboundReceiptsQuery { Page = 1, Size = 5, PendingFinance = 1 }, ct);
            if (!ct.IsCancellationRequested) PendingFinanceCount = finPage.Total;
        }
        catch { }
    }

    private void ClearReceipts()
    {
        foreach (var r in Receipts) r.Dispose();
        Receipts.Clear();
    }

    public void Dispose()
    {
        _listCts?.Cancel();
        _listCts?.Dispose();
        _badgesCts?.Cancel();
        _badgesCts?.Dispose();
        ClearReceipts();
    }
}
