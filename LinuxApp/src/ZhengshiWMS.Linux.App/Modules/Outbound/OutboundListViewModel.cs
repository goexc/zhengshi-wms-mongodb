using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;
using ZhengshiWMS.Linux.Infrastructure.Printing;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

public sealed record PriceStatusFilterOption(string Value, string Label);

public sealed record OutboundVoucherPermissions(
    bool CanViewPrice,
    bool CanEditUnsigned,
    bool CanReceipt,
    bool CanFinanceApprove,
    bool CanDelete);

public sealed class OutboundVoucherMaterialRowVm
{
    public int DisplayIndex { get; }
    public string Name { get; }
    public string Model { get; }
    public string Specification { get; }
    public string Unit { get; }
    public string QuantityText { get; }
    public string? DispatchDiffText { get; }
    public bool HasDispatchDiff => !string.IsNullOrEmpty(DispatchDiffText);
    public bool CanViewPrice { get; }
    public string UnitPriceText { get; }
    public bool IsUnpriced { get; }
    public string LineAmountText { get; }
    public bool IsEvenRow { get; }

    public OutboundVoucherMaterialRowVm(OutboundOrderItem order, OutboundOrderMaterial row, int rowPos, bool canViewPrice)
    {
        DisplayIndex = row.Index > 0 ? row.Index : rowPos + 1;
        Name = string.IsNullOrWhiteSpace(row.Name) ? "-" : row.Name;
        Model = string.IsNullOrWhiteSpace(row.Model) ? "-" : row.Model;
        Specification = string.IsNullOrWhiteSpace(row.Specification) ? "-" : row.Specification;
        Unit = string.IsNullOrWhiteSpace(row.Unit) ? "-" : row.Unit;
        QuantityText = OutboundDomainHelper.FormatQty(row.Quantity);

        var origQty = OutboundDomainHelper.GetOriginalDispatchQty(order, row);
        if (origQty == -1m) DispatchDiffText = "现场新增";
        else if (origQty.HasValue) DispatchDiffText = $"原发 {OutboundDomainHelper.FormatQty(origQty.Value)}";

        CanViewPrice = canViewPrice;
        IsUnpriced = canViewPrice && OutboundDomainHelper.IsReceivableType(order.Type) && row.Price <= 0m;
        UnitPriceText = canViewPrice ? OutboundDomainHelper.FormatUnitPrice(row.Price) : string.Empty;
        LineAmountText = canViewPrice ? OutboundDomainHelper.FormatMoney3(row.Quantity * row.Price) : string.Empty;
        IsEvenRow = rowPos % 2 == 1;
    }
}

public sealed class OutboundOrderRowVm : IDisposable
{
    private readonly OutboundVoucherPermissions _perms;
    private Bitmap? _qrBitmap;

    public OutboundOrderItem Raw { get; }
    public bool CanViewPrice { get; }

    public string Code => Raw.Code;
    public string Type => Raw.Type;
    public string Status => Raw.Status;
    public string CustomerName => string.IsNullOrWhiteSpace(Raw.CustomerName) ? "-" : Raw.CustomerName;
    public string OperatingEntityDisplayName => string.IsNullOrWhiteSpace(Raw.OperatingEntityDisplayName) ? "-" : Raw.OperatingEntityDisplayName;
    public string CarrierName => string.IsNullOrWhiteSpace(Raw.CarrierName) ? "-" : Raw.CarrierName;
    public string TotalAmountCurrencyText => CanViewPrice ? $"¥{OutboundDomainHelper.FormatMoney3(Raw.TotalAmount)}" : "—";
    public string ChineseUpperText => CanViewPrice ? $"人民币{MoneyPrecision.ToChineseUpper(Raw.TotalAmount)}" : string.Empty;
    public string DepartureDateText => Raw.DepartureTime > 0 ? BeijingTime.FormatDate(Raw.DepartureTime) : "-";
    public string ReceiptDateText => Raw.ReceiptTime > 0 ? BeijingTime.FormatDate(Raw.ReceiptTime) : "待签收";
    public string RemarkDisplay => string.IsNullOrWhiteSpace(Raw.Remark) ? "无" : Raw.Remark;
    public string CreatorNameDisplay => string.IsNullOrWhiteSpace(Raw.CreatorName) ? "—" : Raw.CreatorName;
    public string DeliveredByDisplay => string.IsNullOrWhiteSpace(Raw.DeliveredBy) ? "—" : Raw.DeliveredBy;
    public string ApprovedByDisplay => string.IsNullOrWhiteSpace(Raw.ApprovedBy)
        ? "—"
        : (Raw.ApprovedAt > 0 ? $"{Raw.ApprovedBy}（{BeijingTime.FormatDateTime(Raw.ApprovedAt)}）" : Raw.ApprovedBy);

    public string SerialCodeText => $"No. {Raw.Code}";
    public string VoucherSubtitle => CanViewPrice ? "销货发货凭证 · 财务核验联" : "仓库发货凭证 · 无价随货联";
    public string StampText { get; }
    public IBrush StampBrush { get; }
    public bool HasUnpriced => CanViewPrice && OutboundDomainHelper.HasUnpricedMaterial(Raw);
    public bool HasLockFlags => Raw.LockFlags is { Count: > 0 };

    public IReadOnlyList<VoucherBadgeVm> ToolbarFlags { get; }
    public IReadOnlyList<VoucherBadgeVm> MastheadChips { get; }
    public IReadOnlyList<OutboundVoucherMaterialRowVm> MaterialRows { get; }
    public string MaterialCountText => $"共 {MaterialRows.Count} 项";
    public string TotalQuantityText { get; }
    public IReadOnlyList<VoucherAnnexItemVm> AnnexItems { get; }
    public bool HasAnnex => AnnexItems.Count > 0;
    public string AnnexHeading => $"签收回单附件（{AnnexItems.Count} 份，点击查看）";

    public Bitmap? QrBitmap
    {
        get
        {
            if (_qrBitmap is not null || string.IsNullOrWhiteSpace(Raw.Code)) return _qrBitmap;
            var png = LinuxQrCodeHelper.EncodeOrderQrPng(Raw.Code, pixelsPerModule: 5);
            if (png.Length > 0)
            {
                using var ms = new MemoryStream(png);
                _qrBitmap = new Bitmap(ms);
            }
            return _qrBitmap;
        }
    }

    // 逐单互斥操作按钮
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

    public OutboundOrderRowVm(OutboundOrderItem raw, OutboundVoucherPermissions perms)
    {
        Raw = raw;
        _perms = perms;
        CanViewPrice = perms.CanViewPrice;

        var (stampText, stampTone) = OutboundDomainHelper.GetStampInfo(raw);
        StampText = stampText;
        StampBrush = stampTone switch
        {
            "success" => new SolidColorBrush(Color.Parse("#0F766E")),
            "warning" => new SolidColorBrush(Color.Parse("#B45309")),
            "danger" => new SolidColorBrush(Color.Parse("#B91C1C")),
            _ => new SolidColorBrush(Color.Parse("#1D4ED8"))
        };

        var flags = new List<VoucherBadgeVm>();
        if (raw.DeliveryHasMark)
        {
            flags.Add(new VoucherBadgeVm("纸单有涂改", new SolidColorBrush(Color.Parse("#B91C1C")), Brushes.White, new SolidColorBrush(Color.Parse("#B91C1C"))));
        }
        else if (raw.DeliveryChanged)
        {
            flags.Add(new VoucherBadgeVm("现场有改数", new SolidColorBrush(Color.Parse("#B45309")), Brushes.White, new SolidColorBrush(Color.Parse("#B45309"))));
        }
        if (HasUnpriced)
        {
            var cnt = OutboundDomainHelper.GetUnpricedCount(raw);
            flags.Add(new VoucherBadgeVm(cnt > 0 ? $"含未定价 ({cnt}项)" : "含未定价", new SolidColorBrush(Color.Parse("#FEF2F2")), new SolidColorBrush(Color.Parse("#B91C1C")), new SolidColorBrush(Color.Parse("#FCA5A5"))));
        }
        if (!string.IsNullOrWhiteSpace(raw.RejectReason))
        {
            flags.Add(new VoucherBadgeVm($"退回原因：{raw.RejectReason}", new SolidColorBrush(Color.Parse("#FEF2F2")), new SolidColorBrush(Color.Parse("#B91C1C")), new SolidColorBrush(Color.Parse("#FCA5A5"))));
        }
        if (CanViewPrice && raw.LockFlags is { Count: > 0 })
        {
            foreach (var f in raw.LockFlags)
            {
                flags.Add(new VoucherBadgeVm(OutboundDomainHelper.LockFlagLabel(f), new SolidColorBrush(Color.Parse("#FFFBEB")), new SolidColorBrush(Color.Parse("#B45309")), new SolidColorBrush(Color.Parse("#FCD34D"))));
            }
        }
        ToolbarFlags = flags;

        var chips = new List<VoucherBadgeVm>
        {
            new(string.IsNullOrWhiteSpace(raw.Type) ? "出库单" : raw.Type, new SolidColorBrush(Color.Parse("#EFF6FF")), new SolidColorBrush(Color.Parse("#1D4ED8")), new SolidColorBrush(Color.Parse("#BFDBFE")))
        };
        if (CanViewPrice)
        {
            var label = string.IsNullOrWhiteSpace(raw.TaxMode) && string.Equals(raw.FinanceStatus, "pending_review", StringComparison.Ordinal)
                ? "计税待核"
                : TaxModes.Label(raw.TaxMode);
            chips.Add(new VoucherBadgeVm(label, new SolidColorBrush(Color.Parse("#F3F4F6")), new SolidColorBrush(Color.Parse("#374151")), new SolidColorBrush(Color.Parse("#D1D5DB"))));
        }
        MastheadChips = chips;

        var sorted = OutboundDomainHelper.SortedMaterials(raw);
        var matRows = new List<OutboundVoucherMaterialRowVm>(sorted.Count);
        for (var i = 0; i < sorted.Count; i++)
        {
            matRows.Add(new OutboundVoucherMaterialRowVm(raw, sorted[i], i, CanViewPrice));
        }
        MaterialRows = matRows;
        TotalQuantityText = OutboundDomainHelper.FormatQty(OutboundDomainHelper.SumQuantity(sorted));

        var annexes = new List<VoucherAnnexItemVm>();
        if (raw.Annex is { Count: > 0 })
        {
            for (var i = 0; i < raw.Annex.Count; i++)
            {
                var k = raw.Annex[i];
                var fn = Path.GetFileName(k.Split('?', '#')[0]);
                annexes.Add(new VoucherAnnexItemVm(i, k, string.IsNullOrWhiteSpace(fn) ? $"附件{i + 1}" : fn, raw.Annex, raw.Code));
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

public sealed partial class OutboundListViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    public const int QueueAllIndex = 0;
    public const int QueuePendingSignIndex = 1;
    public const int QueuePendingFinanceIndex = 2;
    public const int QueueSignedIndex = 3;

    private readonly IWmsApiClient _apiClient;
    private readonly UserSession _session;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action _onOpenNewDispatch;
    private readonly Action<OutboundOrderItem> _onOpenEditDispatch;
    private readonly Action _onOpenFastReceipt;
    private readonly Action<string, bool> _onNotify;
    private readonly OutboundVoucherPermissions _voucherPermissions;

    private CancellationTokenSource? _listCts;
    private CancellationTokenSource? _badgesCts;
    private bool _optionsLoaded;

    public ObservableCollection<OutboundOrderRowVm> Orders { get; } = [];
    public ObservableCollection<CustomerItem> CustomerFilterOptions { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityFilterOptions { get; } = [];
    public IReadOnlyList<PriceStatusFilterOption> PriceStatusOptions { get; } =
    [
        new("", "全部定价状态"),
        new("has_unpriced", "含未定价物料"),
        new("fully_priced", "已全部定价")
    ];

    [ObservableProperty] private string _scanCode = string.Empty;
    [ObservableProperty] private string _scanHint = string.Empty;
    [ObservableProperty] private int _queueIndex = QueueAllIndex;
    [ObservableProperty] private long _pendingReceiptCount;
    [ObservableProperty] private long _pendingFinanceCount;

    [ObservableProperty] private string _filterCode = string.Empty;
    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _selectedType = "全部";
    [ObservableProperty] private PriceStatusFilterOption _selectedPriceStatus;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _startDateText = string.Empty;
    [ObservableProperty] private string _endDateText = string.Empty;

    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isActionBusy;
    [ObservableProperty] private string _summaryText = "正在加载出库纸单……";

    public bool ShowPriceColumn { get; }
    public bool CanDispatch { get; }
    public bool CanFastOutbound { get; }
    public bool CanFinanceApprove { get; }

    public bool IsQueueAll => QueueIndex == QueueAllIndex;
    public bool IsQueuePendingSign => QueueIndex == QueuePendingSignIndex;
    public bool IsQueuePendingFinance => QueueIndex == QueuePendingFinanceIndex;
    public bool IsQueueSigned => QueueIndex == QueueSignedIndex;
    public string PendingSignQueueLabel => PendingReceiptCount > 0 ? $"待签收 ({PendingReceiptCount})" : "待签收";
    public string PendingFinanceQueueLabel => PendingFinanceCount > 0 ? $"待财务核价 ({PendingFinanceCount})" : "待财务核价";
    public bool ShowPriceStatusFilter => ShowPriceColumn && !IsQueuePendingSign;

    public bool IsTypeAll => string.IsNullOrWhiteSpace(SelectedType) || SelectedType == "全部";
    public bool IsTypeSale => SelectedType == OutboundTypes.Sale;
    public bool IsTypeSample => SelectedType == OutboundTypes.Sample;
    public bool IsTypeGift => SelectedType == OutboundTypes.Gift;

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling((double)TotalCount / Math.Max(1, PageSize));
    public string PageSummary => $"共 {TotalCount} 张单据 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;
    public bool IsEmpty => !IsLoading && Orders.Count == 0;
    public bool HasScanHint => !string.IsNullOrWhiteSpace(ScanHint);

    public OutboundListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        ILinuxDialogService dialogs,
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

        var buttons = session.Permissions.Buttons;
        ShowPriceColumn = PermissionChecker.CanViewOutboundPrice(buttons);
        CanDispatch = PermissionChecker.CanDispatchOutbound(buttons);
        CanFastOutbound = PermissionChecker.CanFastOutbound(buttons);
        CanFinanceApprove = PermissionChecker.CanFinanceApproveOutbound(buttons);

        _voucherPermissions = new OutboundVoucherPermissions(
            CanViewPrice: ShowPriceColumn,
            CanEditUnsigned: CanDispatch,
            CanReceipt: PermissionChecker.CanReceiptOutbound(buttons),
            CanFinanceApprove: CanFinanceApprove,
            CanDelete: PermissionChecker.CanDeleteOutbound(buttons));

        _selectedPriceStatus = PriceStatusOptions[0];
    }

    partial void OnQueueIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsQueueAll));
        OnPropertyChanged(nameof(IsQueuePendingSign));
        OnPropertyChanged(nameof(IsQueuePendingFinance));
        OnPropertyChanged(nameof(IsQueueSigned));
        OnPropertyChanged(nameof(ShowPriceStatusFilter));
    }

    partial void OnPendingReceiptCountChanged(long value) => OnPropertyChanged(nameof(PendingSignQueueLabel));
    partial void OnPendingFinanceCountChanged(long value) => OnPropertyChanged(nameof(PendingFinanceQueueLabel));
    partial void OnScanHintChanged(string value) => OnPropertyChanged(nameof(HasScanHint));

    partial void OnSelectedTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsTypeAll));
        OnPropertyChanged(nameof(IsTypeSale));
        OnPropertyChanged(nameof(IsTypeSample));
        OnPropertyChanged(nameof(IsTypeGift));
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_optionsLoaded)
        {
            _optionsLoaded = true;
            _ = LoadFilterOptionsAsync();
        }

        var locateCode = request.GetParameter<string>("locateCode");
        if (!string.IsNullOrWhiteSpace(locateCode))
        {
            ScanCode = locateCode.Trim();
            await ScanLookupAsync();
            return;
        }

        if (Orders.Count == 0)
        {
            await LoadOrdersAsync();
        }
    }

    public Task RefreshPageAsync() => LoadOrdersAsync();

    public Task RefreshAsync() => LoadOrdersAsync();

    [RelayCommand]
    private async Task SwitchQueueAsync(string? indexText)
    {
        if (!int.TryParse(indexText, out var idx)) return;
        QueueIndex = idx;
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task SelectTypeAsync(string? type)
    {
        SelectedType = string.IsNullOrWhiteSpace(type) ? "全部" : type;
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task QueryAsync()
    {
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task ResetFiltersAsync()
    {
        ScanCode = string.Empty;
        ScanHint = string.Empty;
        FilterCode = string.Empty;
        FilterModel = string.Empty;
        SelectedType = "全部";
        SelectedPriceStatus = PriceStatusOptions[0];
        SelectedCustomer = CustomerFilterOptions.FirstOrDefault();
        SelectedOperatingEntity = OperatingEntityFilterOptions.FirstOrDefault();
        StartDateText = string.Empty;
        EndDateText = string.Empty;
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task ScanLookupAsync()
    {
        var code = (ScanCode ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(code))
        {
            ScanHint = string.Empty;
            FilterCode = string.Empty;
            CurrentPage = 1;
            await LoadOrdersAsync();
            return;
        }

        QueueIndex = QueueAllIndex;
        FilterCode = code;
        CurrentPage = 1;
        await LoadOrdersAsync();

        var hit = Orders.FirstOrDefault(x => string.Equals(x.Code.Trim(), code, StringComparison.OrdinalIgnoreCase))
                  ?? Orders.FirstOrDefault();
        if (hit is null)
        {
            ScanHint = $"未查询到单号「{code}」，请核对后重新扫描。";
            _onNotify($"扫码未找到单号 {code}", true);
        }
        else
        {
            ScanHint = hit.IsDispatched
                ? $"扫码命中待签收单据 {hit.Code}（客户：{hit.CustomerName}），可直接点击单据右上角「现场签收」或「打印 A5R」。"
                : $"已定位单据 {hit.Code}（客户：{hit.CustomerName} · 状态：{hit.Status}）。";
            _onNotify($"扫码定位单据 {hit.Code}", false);
        }
    }

    [RelayCommand]
    private Task PreviousPageAsync()
    {
        if (!CanPrevPage) return Task.CompletedTask;
        CurrentPage--;
        return LoadOrdersAsync();
    }

    [RelayCommand]
    private Task NextPageAsync()
    {
        if (!CanNextPage) return Task.CompletedTask;
        CurrentPage++;
        return LoadOrdersAsync();
    }

    [RelayCommand]
    private void NewDispatch() => _onOpenNewDispatch();

    [RelayCommand]
    private void OpenFastReceipt() => _onOpenFastReceipt();

    [RelayCommand]
    private void EditOrder(OutboundOrderRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowEditButton) return;
        _onOpenEditDispatch(row.Raw);
    }

    [RelayCommand]
    private async Task ConfirmReceiptOrderAsync(OutboundOrderRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowReceiptButton) return;
        if (await _dialogs.ShowConfirmReceiptDialogAsync(row.Raw))
        {
            _onNotify($"送货单 {row.Code} 已确认签收，流转至财务【待核价】", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task PrintOrderAsync(OutboundOrderRowVm? row)
    {
        if (row is null || IsActionBusy) return;
        IsActionBusy = true;
        _onNotify($"正在准备送货单 {row.Code} 打印数据……", false);
        DeliveryPrintDocument? doc = null;
        try
        {
            var materials = await _apiClient.GetOutboundMaterialsAsync(row.Code);
            var company = DeliveryPrintTitleResolver.Resolve(row.Raw, _session.CompanyName);
            doc = new DeliveryPrintDocument(row.Raw, materials, company);
        }
        catch (Exception ex)
        {
            await _dialogs.ShowErrorAsync("加载送货单失败", ApiErrorFormatter.Format(ex));
        }
        finally
        {
            IsActionBusy = false;
        }

        if (doc is not null)
        {
            await _dialogs.ShowDeliveryPrintPreviewAsync(doc);
        }
    }

    [RelayCommand]
    private Task ShowOrderQrAsync(OutboundOrderRowVm? row)
        => row is null ? Task.CompletedTask : _dialogs.ShowOrderQrCodeAsync(row.Raw, () => PrintOrderAsync(row));

    [RelayCommand]
    private Task PreviewAnnexAsync(VoucherAnnexItemVm? annex)
        => annex is null ? Task.CompletedTask : _dialogs.ShowAttachmentsAsync($"签收回单附件 · {annex.DocumentCode}", annex.AllKeys, annex.Index);

    [RelayCommand]
    private async Task FinanceApproveOrderAsync(OutboundOrderRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowFinanceApproveButton) return;
        var canEditCustomer = PermissionChecker.CanEditCustomer(_session.Permissions.Buttons);
        if (await _dialogs.ShowOutboundFinanceApproveDialogAsync(row.Raw, canEditCustomer))
        {
            _onNotify($"出库单 {row.Code} 财务核价/退回处理已完成", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task ReviseOrderAsync(OutboundOrderRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowReviseButton) return;
        if (await _dialogs.ShowOutboundReviseDialogAsync(row.Raw))
        {
            _onNotify($"出库单 {row.Code} 调价已提交并重算财务流水", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task CorrectOrderAsync(OutboundOrderRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowCorrectButton) return;
        var canEditCustomer = PermissionChecker.CanEditCustomer(_session.Permissions.Buttons);
        if (await _dialogs.ShowOutboundCorrectDialogAsync(row.Raw, canEditCustomer))
        {
            _onNotify($"出库单 {row.Code} 原单修正已保存", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task LockOrderAsync(OutboundOrderRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowLockButton) return;
        if (await _dialogs.ShowDocumentLockDialogAsync(
                "出库单",
                [row.Raw.Id],
                [row.Code],
                isUnlock: false,
                submitAction: (req, ct) => _apiClient.LockOutboundAsync(req, ct)))
        {
            _onNotify($"出库单 {row.Code} 已锁定", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task UnlockOrderAsync(OutboundOrderRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowUnlockButton) return;
        if (await _dialogs.ShowDocumentLockDialogAsync(
                "出库单",
                [row.Raw.Id],
                [row.Code],
                isUnlock: true,
                submitAction: (req, ct) => _apiClient.LockOutboundAsync(req, ct)))
        {
            _onNotify($"出库单 {row.Code} 已解锁", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private async Task DeleteOrderAsync(OutboundOrderRowVm? row)
    {
        if (row is null || IsActionBusy || !row.ShowDeleteButton) return;
        if (await _dialogs.ShowOutboundRemoveDialogAsync(row.Raw))
        {
            _onNotify($"出库单 {row.Code} 已安全删除并冲销相关流水", false);
            await LoadOrdersAsync();
        }
    }

    private async Task LoadFilterOptionsAsync()
    {
        try
        {
            var customers = await _apiClient.GetCustomersAsync();
            CustomerFilterOptions.Clear();
            CustomerFilterOptions.Add(new CustomerItem { Id = string.Empty, Name = "全部客户" });
            foreach (var c in customers) CustomerFilterOptions.Add(c);
            SelectedCustomer = CustomerFilterOptions[0];
        }
        catch { }

        try
        {
            var entities = await _apiClient.GetOperatingEntityOptionsAsync("all");
            OperatingEntityFilterOptions.Clear();
            OperatingEntityFilterOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部经营主体", ShortName = "全部经营主体" });
            foreach (var e in entities) OperatingEntityFilterOptions.Add(e);
            SelectedOperatingEntity = OperatingEntityFilterOptions[0];
        }
        catch { }
    }

    private async Task LoadOrdersAsync()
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
            startStr = sDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        }
        if (!string.IsNullOrWhiteSpace(EndDateText))
        {
            if (!BeijingTime.TryParseDate(EndDateText.Trim(), out var eDate))
            {
                await _dialogs.ShowWarningAsync("结束日期格式不正确", "请使用 YYYY-MM-DD 格式，例如 2026-12-31。");
                return;
            }
            endStr = eDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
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
        SummaryText = "正在查询线上出库纸单……";

        var query = new OutboundOrdersQuery
        {
            Page = CurrentPage,
            Size = PageSize,
            Code = string.IsNullOrWhiteSpace(FilterCode) ? null : FilterCode.Trim(),
            Model = string.IsNullOrWhiteSpace(FilterModel) ? null : FilterModel.Trim(),
            Type = IsTypeAll ? null : SelectedType,
            PriceStatus = ShowPriceStatusFilter && !string.IsNullOrWhiteSpace(SelectedPriceStatus?.Value) ? SelectedPriceStatus.Value : null,
            CustomerId = string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? null : SelectedCustomer.Id,
            OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
            StartTime = startStr,
            EndTime = endStr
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
            var page = await _apiClient.GetOutboundOrdersWithMaterialsAsync(query, ct);
            if (ct.IsCancellationRequested) return;

            ClearOrders();
            foreach (var item in page.List ?? [])
            {
                Orders.Add(new OutboundOrderRowVm(item, _voucherPermissions));
            }
            TotalCount = page.Total;
            SummaryText = Orders.Count == 0
                ? "当前筛选条件下暂无出库单。"
                : $"已加载 {Orders.Count} 张黄联纸单（共 {TotalCount} 张）";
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
            var signPage = await _apiClient.GetOutboundOrdersAsync(new OutboundOrdersQuery { Page = 1, Size = 5, Status = OutboundStatuses.Dispatched }, ct);
            if (!ct.IsCancellationRequested) PendingReceiptCount = signPage.Total;

            if (CanFinanceApprove)
            {
                var finPage = await _apiClient.GetOutboundOrdersAsync(new OutboundOrdersQuery { Page = 1, Size = 5, Status = OutboundStatuses.Signed, PendingFinance = 1 }, ct);
                if (!ct.IsCancellationRequested) PendingFinanceCount = finPage.Total;
            }
        }
        catch { }
    }

    private void ClearOrders()
    {
        foreach (var o in Orders) o.Dispose();
        Orders.Clear();
    }

    public void Dispose()
    {
        _listCts?.Cancel();
        _listCts?.Dispose();
        _badgesCts?.Cancel();
        _badgesCts?.Dispose();
        ClearOrders();
    }
}
