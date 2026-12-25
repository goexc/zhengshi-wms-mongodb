using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Finance;

public sealed record FilterChoice(string Value, string Label);

public sealed class FinanceLedgerRowVm
{
    public FinanceDocumentKind Kind { get; }
    public string Id { get; }
    public long Version { get; }
    public string PartnerId { get; }
    public string PartnerName { get; }
    public string EntityDisplay { get; }
    public string DocumentNumber { get; }
    public string PrimaryDateText { get; }
    public string IssueDateText { get; }
    public string DueDateText { get; }
    public string RedemptionDateText { get; }
    public AcceptanceDueAlertKind DueAlertKind { get; }
    public string DueAlertLabel => FinanceDomainHelper.AcceptanceDueAlertLabel(DueAlertKind);
    public bool IsDueOverdue => DueAlertKind == AcceptanceDueAlertKind.Overdue;
    public bool IsDueSoon => DueAlertKind == AcceptanceDueAlertKind.DueSoon;
    public string TaxRateText { get; }
    public string AmountExclTaxText { get; }
    public string TaxAmountText { get; }
    public string MainAmountText { get; }
    public string Status { get; }
    public string StatusLabel { get; }
    public bool IsVoided => string.Equals(Status, FinanceDocumentStatuses.Voided, StringComparison.Ordinal);
    public bool CanEditRow => Kind == FinanceDocumentKind.Acceptance
        ? string.Equals(Status, FinanceDocumentStatuses.Pending, StringComparison.Ordinal)
        : string.Equals(Status, FinanceDocumentStatuses.Active, StringComparison.Ordinal);
    public bool CanRedeemRow => Kind == FinanceDocumentKind.Acceptance
        && string.Equals(Status, FinanceDocumentStatuses.Pending, StringComparison.Ordinal);
    public bool CanReverseRow => Kind == FinanceDocumentKind.Acceptance
        && string.Equals(Status, FinanceDocumentStatuses.Redeemed, StringComparison.Ordinal);
    public bool ShowRedeemAction { get; }
    public bool ShowReverseAction { get; }
    public bool CanVoidRow => CanEditRow;
    public IReadOnlyList<string> Annex { get; }
    public int AnnexCount => Annex.Count;
    public string AnnexText => Annex.Count > 0 ? $"{Annex.Count} 个" : "-";
    public string RelatedCodesText { get; }
    public string Remark { get; }

    public CustomerAcceptanceItem? RawAcceptance { get; }
    public CustomerInvoiceItem? RawCustomerInvoice { get; }
    public SupplierInvoiceItem? RawSupplierInvoice { get; }

    public FinanceLedgerRowVm(CustomerAcceptanceItem item, bool canRedeem = true, bool canReverse = true)
    {
        Kind = FinanceDocumentKind.Acceptance;
        RawAcceptance = item;
        Id = item.Id;
        Version = item.Version;
        PartnerId = item.CustomerId;
        PartnerName = item.CustomerName;
        EntityDisplay = FinanceDomainHelper.FormatOperatingEntityDisplay(item.OperatingEntityShortName, item.OperatingEntityName);
        DocumentNumber = item.BillNumber;
        PrimaryDateText = BeijingTime.FormatDate(item.ReceivedDate);
        IssueDateText = BeijingTime.FormatDate(item.IssueDate);
        DueDateText = BeijingTime.FormatDate(item.DueDate);
        RedemptionDateText = item.RedemptionDate > 0 ? BeijingTime.FormatDate(item.RedemptionDate) : "—";
        DueAlertKind = FinanceDomainHelper.EvaluateAcceptanceDueAlert(item.Status, item.DueDate);
        TaxRateText = "-";
        AmountExclTaxText = "-";
        TaxAmountText = "-";
        MainAmountText = FinanceDomainHelper.FormatMoney2(item.Amount);
        Status = item.Status;
        StatusLabel = FinanceDomainHelper.AcceptanceStatusLabel(item.Status);
        ShowRedeemAction = canRedeem && CanRedeemRow;
        ShowReverseAction = canReverse && CanReverseRow;
        Annex = item.Annex;
        RelatedCodesText = string.Empty;
        Remark = item.Remark;
    }

    public FinanceLedgerRowVm(CustomerInvoiceItem item)
    {
        Kind = FinanceDocumentKind.CustomerInvoice;
        RawCustomerInvoice = item;
        Id = item.Id;
        Version = item.Version;
        PartnerId = item.CustomerId;
        PartnerName = item.CustomerName;
        EntityDisplay = FinanceDomainHelper.FormatOperatingEntityDisplay(item.OperatingEntityShortName, item.OperatingEntityName);
        DocumentNumber = item.InvoiceNumber;
        PrimaryDateText = BeijingTime.FormatDate(item.InvoiceDate);
        IssueDateText = "-";
        DueDateText = "-";
        RedemptionDateText = "-";
        DueAlertKind = AcceptanceDueAlertKind.None;
        TaxRateText = $"{item.TaxRate:0.##}%";
        AmountExclTaxText = FinanceDomainHelper.FormatMoney2(item.AmountExcludingTax);
        TaxAmountText = FinanceDomainHelper.FormatMoney2(item.TaxAmount);
        MainAmountText = FinanceDomainHelper.FormatMoney2(item.TotalAmount);
        Status = item.Status;
        StatusLabel = FinanceDomainHelper.InvoiceStatusLabel(item.Status);
        Annex = item.Annex;
        RelatedCodesText = item.RelatedCodes.Count > 0 ? string.Join("、", item.RelatedCodes) : "—";
        Remark = item.Remark;
    }

    public FinanceLedgerRowVm(SupplierInvoiceItem item)
    {
        Kind = FinanceDocumentKind.SupplierInvoice;
        RawSupplierInvoice = item;
        Id = item.Id;
        Version = item.Version;
        PartnerId = item.SupplierId;
        PartnerName = item.SupplierName;
        EntityDisplay = FinanceDomainHelper.FormatOperatingEntityDisplay(item.OperatingEntityShortName, item.OperatingEntityName);
        DocumentNumber = item.InvoiceNumber;
        PrimaryDateText = BeijingTime.FormatDate(item.InvoiceDate);
        IssueDateText = "-";
        DueDateText = "-";
        RedemptionDateText = "-";
        DueAlertKind = AcceptanceDueAlertKind.None;
        TaxRateText = $"{item.TaxRate:0.##}%";
        AmountExclTaxText = FinanceDomainHelper.FormatMoney2(item.AmountExcludingTax);
        TaxAmountText = FinanceDomainHelper.FormatMoney2(item.TaxAmount);
        MainAmountText = FinanceDomainHelper.FormatMoney2(item.TotalAmount);
        Status = item.Status;
        StatusLabel = FinanceDomainHelper.InvoiceStatusLabel(item.Status);
        Annex = item.Annex;
        RelatedCodesText = item.RelatedCodes.Count > 0 ? string.Join("、", item.RelatedCodes) : "—";
        Remark = item.Remark;
    }
}

/// <summary>
/// 客户承兑 / 销售开票记录 / 进项发票记录 三合一财务台账 ViewModel。
/// </summary>
public sealed partial class FinanceDocumentLedgerViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private bool _initialized;
    private bool _optionsLoaded;
    private CancellationTokenSource? _loadCts;
    private int _loadGeneration;

    public FinanceDocumentKind Kind { get; }
    public bool IsAcceptance => Kind == FinanceDocumentKind.Acceptance;
    public bool IsInvoice => Kind is FinanceDocumentKind.CustomerInvoice or FinanceDocumentKind.SupplierInvoice;
    public bool IsCustomerInvoice => Kind == FinanceDocumentKind.CustomerInvoice;
    public bool IsSupplierInvoice => Kind == FinanceDocumentKind.SupplierInvoice;

    public bool CanView { get; }
    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanRedeem { get; }
    public bool CanReverse { get; }
    public bool CanVoid { get; }

    public string PartnerColumnHeader => IsSupplierInvoice ? "供应商" : "客户";
    public string NumberColumnHeader => IsAcceptance ? "票据号码" : "发票号码";
    public string PrimaryDateColumnHeader => IsAcceptance ? "收票日期" : "开票日期";
    public string MainAmountColumnHeader => IsAcceptance ? "票面金额" : "价税合计";
    public string AddButtonText => Kind switch
    {
        FinanceDocumentKind.Acceptance => "+ 登记客户承兑",
        FinanceDocumentKind.CustomerInvoice => "+ 登记销售开票",
        _ => "+ 登记进项发票"
    };
    public string KeywordPlaceholder => IsAcceptance ? "票据号码 / 客户名" : (IsSupplierInvoice ? "发票号码 / 供应商名" : "发票号码 / 客户名");
    public string DateRangeLabel => IsAcceptance ? "收票日期" : "开票日期";

    public string Kpi1Label => "筛选记录数";
    public string Kpi2Label => IsAcceptance ? "票面总金额" : "有效未税金额";
    public string Kpi3Label => IsAcceptance ? "待到账金额" : "有效税额";
    public string Kpi4Label => IsAcceptance ? "已到账金额" : "有效价税合计";
    public string Kpi5Label => IsAcceptance ? "逾期未到账 / 作废" : "已作废金额";

    public IReadOnlyList<FilterChoice> StatusOptions { get; }
    public IReadOnlyList<FilterChoice> DueStateOptions { get; } =
    [
        new("", "全部到期状态"),
        new(FinanceDocumentStatuses.DueStateOverdue, "已逾期未到账"),
        new(FinanceDocumentStatuses.DueStateSoon, "7 日内到期")
    ];
    public IReadOnlyList<FilterChoice> TaxRateOptions { get; } =
    [
        new("", "全部税率"),
        new("0", "0%"),
        new("1", "1%"),
        new("3", "3%"),
        new("6", "6%"),
        new("9", "9%"),
        new("13", "13%")
    ];

    public ObservableCollection<PartnerSelectOption> PartnerFilterOptions { get; } = [];
    public ObservableCollection<OperatingEntityOption> EntityFilterOptions { get; } = [];
    public ObservableCollection<FinanceLedgerRowVm> Rows { get; } = [];

    [ObservableProperty] private FinanceLedgerRowVm? _selectedRow;
    [ObservableProperty] private string _filterPartnerId = string.Empty;
    [ObservableProperty] private string _filterOperatingEntityId = string.Empty;
    [ObservableProperty] private string _filterKeyword = string.Empty;
    [ObservableProperty] private string _filterStatus = string.Empty;
    [ObservableProperty] private string _filterDateStart = string.Empty;
    [ObservableProperty] private string _filterDateEnd = string.Empty;
    [ObservableProperty] private string _filterDueStart = string.Empty;
    [ObservableProperty] private string _filterDueEnd = string.Empty;
    [ObservableProperty] private string _filterRedemptionStart = string.Empty;
    [ObservableProperty] private string _filterRedemptionEnd = string.Empty;
    [ObservableProperty] private string _filterDueState = string.Empty;
    [ObservableProperty] private string _filterTaxRate = string.Empty;
    [ObservableProperty] private bool _isMoreFiltersOpen;

    [ObservableProperty] private string _kpi1Value = "0 条";
    [ObservableProperty] private string _kpi2Value = "¥0.00";
    [ObservableProperty] private string _kpi3Value = "¥0.00";
    [ObservableProperty] private string _kpi4Value = "¥0.00";
    [ObservableProperty] private string _kpi5Value = "¥0.00";

    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private int _page = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string MoreFiltersButtonText => IsMoreFiltersOpen ? "收起更多筛选" : "更多筛选";

    public FinanceDocumentLedgerViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        FinanceDocumentKind kind,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Kind = kind;
        _onNotify = onNotify;

        var buttons = session.Permissions.Buttons;
        if (kind == FinanceDocumentKind.Acceptance)
        {
            CanView = PermissionChecker.CanViewFinanceAcceptance(buttons);
            CanAdd = PermissionChecker.CanAddFinanceAcceptance(buttons);
            CanEdit = PermissionChecker.CanEditFinanceAcceptance(buttons);
            CanRedeem = PermissionChecker.CanRedeemFinanceAcceptance(buttons);
            CanReverse = PermissionChecker.CanReverseFinanceAcceptance(buttons);
            CanVoid = PermissionChecker.CanVoidFinanceAcceptance(buttons);
            StatusOptions =
            [
                new("", "全部状态"),
                new(FinanceDocumentStatuses.Pending, "待到账"),
                new(FinanceDocumentStatuses.Redeemed, "已到账"),
                new(FinanceDocumentStatuses.Voided, "已作废")
            ];
        }
        else if (kind == FinanceDocumentKind.CustomerInvoice)
        {
            CanView = PermissionChecker.CanViewFinanceInvoice(buttons);
            CanAdd = PermissionChecker.CanAddFinanceInvoice(buttons);
            CanEdit = PermissionChecker.CanEditFinanceInvoice(buttons);
            CanVoid = PermissionChecker.CanVoidFinanceInvoice(buttons);
            StatusOptions =
            [
                new("", "全部状态"),
                new(FinanceDocumentStatuses.Active, "有效"),
                new(FinanceDocumentStatuses.Voided, "已作废")
            ];
        }
        else
        {
            CanView = PermissionChecker.CanViewSupplierInvoice(buttons);
            CanAdd = PermissionChecker.CanAddSupplierInvoice(buttons);
            CanEdit = PermissionChecker.CanEditSupplierInvoice(buttons);
            CanVoid = PermissionChecker.CanVoidSupplierInvoice(buttons);
            StatusOptions =
            [
                new("", "全部状态"),
                new(FinanceDocumentStatuses.Active, "有效"),
                new(FinanceDocumentStatuses.Voided, "已作废")
            ];
        }
    }

    partial void OnIsMoreFiltersOpenChanged(bool value) => OnPropertyChanged(nameof(MoreFiltersButtonText));

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!CanView) return;

        var incomingCustomerId = request.GetParameter<string>("customer_id");
        var incomingSupplierId = request.GetParameter<string>("supplier_id");
        var incomingPartnerId = IsSupplierInvoice ? incomingSupplierId : incomingCustomerId;
        var incomingPartnerName = IsSupplierInvoice
            ? request.GetParameter<string>("supplier_name")
            : request.GetParameter<string>("customer_name");

        if (!_initialized)
        {
            _initialized = true;
            await LoadFilterOptionsAsync();
            if (!string.IsNullOrWhiteSpace(incomingPartnerId))
            {
                ApplyIncomingPartnerFilter(incomingPartnerId.Trim(), incomingPartnerName);
            }
            await LoadPageAsync();
        }
        else if (!string.IsNullOrWhiteSpace(incomingPartnerId))
        {
            if (!_optionsLoaded) await LoadFilterOptionsAsync();
            ApplyIncomingPartnerFilter(incomingPartnerId.Trim(), incomingPartnerName);
            await LoadPageAsync();
        }
    }

    private void ApplyIncomingPartnerFilter(string partnerId, string? partnerName)
    {
        FilterOperatingEntityId = string.Empty;
        FilterKeyword = string.Empty;
        FilterStatus = string.Empty;
        FilterDateStart = string.Empty;
        FilterDateEnd = string.Empty;
        FilterDueStart = string.Empty;
        FilterDueEnd = string.Empty;
        FilterRedemptionStart = string.Empty;
        FilterRedemptionEnd = string.Empty;
        FilterDueState = string.Empty;
        FilterTaxRate = string.Empty;
        Page = 1;

        if (!PartnerFilterOptions.Any(p => string.Equals(p.Id, partnerId, StringComparison.Ordinal)))
        {
            var label = string.IsNullOrWhiteSpace(partnerName) ? partnerId : partnerName.Trim();
            PartnerFilterOptions.Add(new PartnerSelectOption(partnerId, label, string.Empty, string.Empty));
        }
        FilterPartnerId = partnerId;
    }

    public async Task RefreshPageAsync()
    {
        if (!CanView) return;
        if (!_optionsLoaded) await LoadFilterOptionsAsync();
        await LoadPageAsync();
    }

    private async Task LoadFilterOptionsAsync()
    {
        try
        {
            var prevPartner = FilterPartnerId;
            var prevEntity = FilterOperatingEntityId;
            var entityTask = _apiClient.GetOperatingEntityOptionsAsync("all");
            PartnerFilterOptions.Clear();
            PartnerFilterOptions.Add(new PartnerSelectOption(string.Empty, IsSupplierInvoice ? "全部供应商" : "全部客户", string.Empty, string.Empty));
            if (IsSupplierInvoice)
            {
                var suppliers = await _apiClient.GetSuppliersAsync();
                foreach (var s in suppliers)
                {
                    PartnerFilterOptions.Add(new PartnerSelectOption(s.Id, s.Name, s.Code, s.OperatingEntityId));
                }
            }
            else
            {
                var customers = await _apiClient.GetCustomersAsync();
                foreach (var c in customers)
                {
                    PartnerFilterOptions.Add(new PartnerSelectOption(c.Id, c.Name, c.Code, c.OperatingEntityId));
                }
            }

            var entities = await entityTask;
            EntityFilterOptions.Clear();
            EntityFilterOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部我方主体" });
            foreach (var e in entities)
            {
                EntityFilterOptions.Add(e);
            }

            if (!string.IsNullOrWhiteSpace(prevPartner) && PartnerFilterOptions.Any(p => string.Equals(p.Id, prevPartner, StringComparison.Ordinal)))
            {
                FilterPartnerId = prevPartner;
            }
            if (!string.IsNullOrWhiteSpace(prevEntity) && EntityFilterOptions.Any(e => string.Equals(e.Id, prevEntity, StringComparison.Ordinal)))
            {
                FilterOperatingEntityId = prevEntity;
            }
            _optionsLoaded = true;
        }
        catch
        {
            _optionsLoaded = false;
        }
    }

    [RelayCommand]
    private void ToggleMoreFilters() => IsMoreFiltersOpen = !IsMoreFiltersOpen;

    [RelayCommand]
    public async Task SearchAsync()
    {
        Page = 1;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task ResetFiltersAsync()
    {
        FilterPartnerId = string.Empty;
        FilterOperatingEntityId = string.Empty;
        FilterKeyword = string.Empty;
        FilterStatus = string.Empty;
        FilterDateStart = string.Empty;
        FilterDateEnd = string.Empty;
        FilterDueStart = string.Empty;
        FilterDueEnd = string.Empty;
        FilterRedemptionStart = string.Empty;
        FilterRedemptionEnd = string.Empty;
        FilterDueState = string.Empty;
        FilterTaxRate = string.Empty;
        Page = 1;
        await LoadPageAsync();
    }

    [RelayCommand]
    public async Task LoadPageAsync()
    {
        if (!CanView) return;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        var generation = ++_loadGeneration;

        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            if (Kind == FinanceDocumentKind.Acceptance)
            {
                var data = await _apiClient.GetCustomerAcceptancesAsync(new CustomerDocumentPageQuery
                {
                    Page = Page,
                    Size = PageSize,
                    CustomerId = FilterPartnerId,
                    OperatingEntityId = FilterOperatingEntityId,
                    Keyword = FilterKeyword,
                    Status = FilterStatus,
                    DateStart = FilterDateStart,
                    DateEnd = FilterDateEnd,
                    DueStart = FilterDueStart,
                    DueEnd = FilterDueEnd,
                    RedemptionStart = FilterRedemptionStart,
                    RedemptionEnd = FilterRedemptionEnd,
                    DueState = FilterDueState
                }, ct);
                if (generation != _loadGeneration || ct.IsCancellationRequested) return;
                Rows.Clear();
                TotalCount = data.Total;
                foreach (var item in data.List) Rows.Add(new FinanceLedgerRowVm(item, CanRedeem, CanReverse));
                Kpi1Value = $"{data.Summary.Count:N0} 条";
                Kpi2Value = FinanceDomainHelper.FormatMoney2(data.Summary.Amount);
                Kpi3Value = FinanceDomainHelper.FormatMoney2(data.Summary.PendingAmount);
                Kpi4Value = FinanceDomainHelper.FormatMoney2(data.Summary.RedeemedAmount);
                Kpi5Value = $"{FinanceDomainHelper.FormatMoney2(data.Summary.OverdueAmount)} / 作废 {FinanceDomainHelper.FormatMoney2(data.Summary.VoidedAmount)}";
                _onNotify($"客户承兑已加载：共 {TotalCount} 条", false);
            }
            else if (Kind == FinanceDocumentKind.CustomerInvoice)
            {
                var data = await _apiClient.GetCustomerInvoicesAsync(new CustomerDocumentPageQuery
                {
                    Page = Page,
                    Size = PageSize,
                    CustomerId = FilterPartnerId,
                    OperatingEntityId = FilterOperatingEntityId,
                    Keyword = FilterKeyword,
                    Status = FilterStatus,
                    DateStart = FilterDateStart,
                    DateEnd = FilterDateEnd,
                    TaxRate = FilterTaxRate
                }, ct);
                if (generation != _loadGeneration || ct.IsCancellationRequested) return;
                Rows.Clear();
                TotalCount = data.Total;
                foreach (var item in data.List) Rows.Add(new FinanceLedgerRowVm(item));
                Kpi1Value = $"{data.Summary.Count:N0} 条";
                Kpi2Value = FinanceDomainHelper.FormatMoney2(data.Summary.AmountExcludingTax);
                Kpi3Value = FinanceDomainHelper.FormatMoney2(data.Summary.TaxAmount);
                Kpi4Value = FinanceDomainHelper.FormatMoney2(data.Summary.TotalAmount);
                Kpi5Value = FinanceDomainHelper.FormatMoney2(data.Summary.VoidedAmount);
                _onNotify($"销售开票记录已加载：共 {TotalCount} 条", false);
            }
            else
            {
                var data = await _apiClient.GetSupplierInvoicesAsync(new SupplierInvoicePageQuery
                {
                    Page = Page,
                    Size = PageSize,
                    SupplierId = FilterPartnerId,
                    OperatingEntityId = FilterOperatingEntityId,
                    Keyword = FilterKeyword,
                    Status = FilterStatus,
                    DateStart = FilterDateStart,
                    DateEnd = FilterDateEnd,
                    TaxRate = FilterTaxRate
                }, ct);
                if (generation != _loadGeneration || ct.IsCancellationRequested) return;
                Rows.Clear();
                TotalCount = data.Total;
                foreach (var item in data.List) Rows.Add(new FinanceLedgerRowVm(item));
                Kpi1Value = $"{data.Summary.Count:N0} 条";
                Kpi2Value = FinanceDomainHelper.FormatMoney2(data.Summary.AmountExcludingTax);
                Kpi3Value = FinanceDomainHelper.FormatMoney2(data.Summary.TaxAmount);
                Kpi4Value = FinanceDomainHelper.FormatMoney2(data.Summary.TotalAmount);
                Kpi5Value = FinanceDomainHelper.FormatMoney2(data.Summary.VoidedAmount);
                _onNotify($"进项发票记录已加载：共 {TotalCount} 条", false);
            }
            SelectedRow = Rows.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (generation == _loadGeneration)
            {
                ErrorMessage = ApiErrorFormatter.Format(ex);
                _onNotify($"加载财务台账失败：{ErrorMessage}", true);
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                IsLoading = false;
            }
        }
    }

    public void Dispose()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
    }

    [RelayCommand]
    private async Task AddDocumentAsync()
    {
        if (!CanAdd) return;
        if (_dialogs.ShowFinanceDocumentEditorDialog(Kind, defaultPartnerId: FilterPartnerId))
        {
            _onNotify("已登记财务凭证记录", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task ViewDetailAsync(FinanceLedgerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null) return;
        try
        {
            if (Kind == FinanceDocumentKind.Acceptance)
            {
                var detail = await _apiClient.GetCustomerAcceptanceDetailAsync(row.Id);
                _dialogs.ShowFinanceAcceptanceDetailDialog(detail);
            }
            else if (Kind == FinanceDocumentKind.CustomerInvoice)
            {
                var detail = await _apiClient.GetCustomerInvoiceDetailAsync(row.Id);
                _dialogs.ShowFinanceCustomerInvoiceDetailDialog(detail);
            }
            else
            {
                var detail = await _apiClient.GetSupplierInvoiceDetailAsync(row.Id);
                _dialogs.ShowFinanceSupplierInvoiceDetailDialog(detail);
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("加载详情失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task EditDocumentAsync(FinanceLedgerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanEdit || !row.CanEditRow) return;
        try
        {
            bool saved;
            if (Kind == FinanceDocumentKind.Acceptance)
            {
                var latest = await _apiClient.GetCustomerAcceptanceDetailAsync(row.Id);
                if (!string.Equals(latest.Status, FinanceDocumentStatuses.Pending, StringComparison.Ordinal))
                {
                    _dialogs.ShowWarning("状态已变更", "该承兑已非「待到账」状态，不可编辑，列表将自动刷新。");
                    await LoadPageAsync();
                    return;
                }
                saved = _dialogs.ShowFinanceDocumentEditorDialog(Kind, editingAcceptance: latest);
            }
            else if (Kind == FinanceDocumentKind.CustomerInvoice)
            {
                var latest = await _apiClient.GetCustomerInvoiceDetailAsync(row.Id);
                if (!string.Equals(latest.Status, FinanceDocumentStatuses.Active, StringComparison.Ordinal))
                {
                    _dialogs.ShowWarning("状态已变更", "该销售开票记录已作废，不可编辑，列表将自动刷新。");
                    await LoadPageAsync();
                    return;
                }
                saved = _dialogs.ShowFinanceDocumentEditorDialog(Kind, editingCustomerInvoice: latest);
            }
            else
            {
                var latest = await _apiClient.GetSupplierInvoiceDetailAsync(row.Id);
                if (!string.Equals(latest.Status, FinanceDocumentStatuses.Active, StringComparison.Ordinal))
                {
                    _dialogs.ShowWarning("状态已变更", "该进项发票记录已作废，不可编辑，列表将自动刷新。");
                    await LoadPageAsync();
                    return;
                }
                saved = _dialogs.ShowFinanceDocumentEditorDialog(Kind, editingSupplierInvoice: latest);
            }

            if (saved)
            {
                _onNotify($"已更新单据「{row.DocumentNumber}」", false);
                await LoadPageAsync();
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("无法编辑", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task RedeemAcceptanceAsync(FinanceLedgerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || Kind != FinanceDocumentKind.Acceptance || !CanRedeem || !row.CanRedeemRow) return;
        try
        {
            var latest = await _apiClient.GetCustomerAcceptanceDetailAsync(row.Id);
            if (!string.Equals(latest.Status, FinanceDocumentStatuses.Pending, StringComparison.Ordinal))
            {
                _dialogs.ShowWarning("状态已变更", "该承兑已非待到账状态，请刷新核对。");
                await LoadPageAsync();
                return;
            }
            if (_dialogs.ShowAcceptanceRedeemDialog(latest))
            {
                _onNotify($"承兑 {latest.BillNumber} 已确认到账", false);
                await LoadPageAsync();
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("打开到账窗口失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task ReverseAcceptanceAsync(FinanceLedgerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || Kind != FinanceDocumentKind.Acceptance || !CanReverse || !row.CanReverseRow) return;

        var reason = _dialogs.PromptText(
            "撤销承兑到账",
            $"确定撤销承兑「{row.DocumentNumber}（{row.PartnerName}，{row.MainAmountText}）」的到账状态吗？\r\n自动生成的回款将被冲销并恢复客户应收；关联的既有人工回款仅解除绑定不改余额。\r\n请输入撤销原因（必填）：",
            placeholder: "例如：银行退票 / 误点到账",
            confirmButtonText: "确认撤销",
            required: true,
            requiredMessage: "请填写撤销到账原因",
            maxLength: 1000);
        if (string.IsNullOrWhiteSpace(reason)) return;

        await ExecuteIdempotentStatusActionAsync(
            "acceptance-reverse",
            "撤销承兑到账",
            row,
            reason,
            (req, ct) => _apiClient.ReverseCustomerAcceptanceAsync(req, ct));
    }

    [RelayCommand]
    private async Task VoidDocumentAsync(FinanceLedgerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanVoid || !row.CanVoidRow) return;

        var maxLen = IsSupplierInvoice ? 500 : 1000;
        var extraHint = IsInvoice ? "\r\n提示：作废后原发票号码仍保留唯一占用，但会释放其对关联出入库单的自动引用锁。" : "\r\n提示：作废后原票据号码仍保留唯一占用，记录不可再编辑或到账。";
        var reason = _dialogs.PromptText(
            "作废财务登记",
            $"确定作废「{row.DocumentNumber}（{row.PartnerName}，{row.MainAmountText}）」吗？{extraHint}\r\n请输入作废原因（必填）：",
            placeholder: "例如：登记错误 / 发票红冲重开",
            confirmButtonText: "确认作废",
            required: true,
            requiredMessage: "请填写作废原因",
            maxLength: maxLen);
        if (string.IsNullOrWhiteSpace(reason)) return;

        var prefix = Kind switch
        {
            FinanceDocumentKind.Acceptance => "acceptance-void",
            FinanceDocumentKind.CustomerInvoice => "invoice-void",
            _ => "supplier-invoice-void"
        };

        await ExecuteIdempotentStatusActionAsync(
            prefix,
            "作废登记",
            row,
            reason,
            (req, ct) => Kind switch
            {
                FinanceDocumentKind.Acceptance => _apiClient.VoidCustomerAcceptanceAsync(req, ct),
                FinanceDocumentKind.CustomerInvoice => _apiClient.VoidCustomerInvoiceAsync(req, ct),
                _ => _apiClient.VoidSupplierInvoiceAsync(req, ct)
            });
    }

    private async Task ExecuteIdempotentStatusActionAsync(
        string keyPrefix,
        string actionName,
        FinanceLedgerRowVm row,
        string reason,
        Func<CustomerDocumentVoidRequest, CancellationToken, Task> submit)
    {
        var coordinator = new IdempotentWriteCoordinator(keyPrefix);
        while (true)
        {
            var res = await coordinator.ExecuteAsync<bool>(async (idempotencyKey, ct) =>
            {
                var req = new CustomerDocumentVoidRequest
                {
                    Id = row.Id,
                    Version = row.Version,
                    Reason = reason.Trim(),
                    IdempotencyKey = idempotencyKey
                };
                await submit(req, ct);
                return true;
            });

            if (res.Outcome == IdempotentSubmitOutcome.Succeeded)
            {
                _onNotify($"{actionName}成功：{row.DocumentNumber}", false);
                await LoadPageAsync();
                return;
            }
            if (res.Outcome == IdempotentSubmitOutcome.UncertainLocked)
            {
                var retry = _dialogs.Confirm(
                    $"{actionName}结果未确认",
                    $"{res.ErrorMessage}\r\n\r\n选择「是」沿用同一防重凭证重试确认；选择「否」取消并刷新列表核对最新状态。",
                    warning: true);
                if (retry) continue;
                await LoadPageAsync();
                return;
            }
            _dialogs.ShowError($"{actionName}失败", res.ErrorMessage ?? "请求被拒绝");
            return;
        }
    }

    [RelayCommand]
    private async Task OpenRowAttachmentsAsync(FinanceLedgerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || row.Annex.Count == 0) return;
        await _dialogs.OpenAttachmentAsync(row.Annex[0], row.Annex);
    }
}
