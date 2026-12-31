using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

/// <summary>
/// 入库报表页（/inbound/report）ViewModel：支持供应商采购/外协 与 客户退货双方向对账、
/// 按物料/按单据双视图、严格价格权限隔离、ClosedXML 1:1 导出与 A4 横向多页打印预览。
/// </summary>
public sealed partial class InboundReportViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly UserSession _session;
    private readonly ILinuxDialogService _dialogs;
    private readonly IExcelReportExporter _excelExporter;
    private readonly Action<string, bool> _onNotify;

    private List<SupplierItem> _allSuppliers = [];
    private List<CustomerItem> _allCustomers = [];
    private readonly CancellationTokenSource _disposeCts = new();
    private CancellationTokenSource? _searchCts;
    private int _searchSeq;
    private bool _optionsLoaded;

    private InboundReportSnapshot _snapshot = InboundReportBuilder.Analyze([]);
    private InboundReportSide _searchedSide = InboundReportSide.Supplier;
    private string _searchedPartnerName = string.Empty;
    private string _searchedType = string.Empty;
    private string _searchedFilterEntityName = string.Empty;
    private string _searchedStartDate = string.Empty;
    private string _searchedEndDate = string.Empty;

    public bool CanViewPrice { get; }
    public ObservableCollection<SupplierItem> FilteredSuppliers { get; } = [];
    public ObservableCollection<CustomerItem> FilteredCustomers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<InboundReportRowModel> DisplayRows { get; } = [];
    public IReadOnlyList<string> SupplierTypeOptions { get; } = ["全部类型", InboundTypes.Purchase, InboundTypes.Outsourcing];

    [ObservableProperty] private InboundReportSide _side = InboundReportSide.Supplier;
    [ObservableProperty] private string _partnerSearchKeyword = string.Empty;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private string _selectedSupplierType = "全部类型";
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _startDateText;
    [ObservableProperty] private string _endDateText;
    [ObservableProperty] private InboundReportViewMode _viewMode = InboundReportViewMode.ByMaterial;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasSearched;
    [ObservableProperty] private string _statusMessage = "请选择对账方向与起止日期（YYYY-MM-DD）后点击「生成汇总表」。";
    [ObservableProperty] private string _errorMessage = string.Empty;

    public bool IsSupplierSide => Side == InboundReportSide.Supplier;
    public bool IsCustomerSide => Side == InboundReportSide.Customer;
    public bool IsMaterialMode => ViewMode == InboundReportViewMode.ByMaterial;
    public bool IsOrderMode => ViewMode == InboundReportViewMode.ByOrder;
    public bool HasData => _snapshot.Records.Count > 0;
    public bool CanExportOrPrint => !IsLoading && HasData;
    public bool HasUnpricedLines => CanViewPrice && _snapshot.UnpricedLineCount > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public string PartnerFilterPlaceholder => IsCustomerSide ? "搜索退货客户…" : "搜索供应商…";

    public string CompanyTitle => InboundReportBuilder.ResolveCompanyTitle(
        HasSearched ? _searchedFilterEntityName : SelectedOperatingEntity?.Name,
        _snapshot.Records,
        _session.CompanyName);

    public string ReportHeaderBanner
    {
        get
        {
            var activeSide = HasSearched ? _searchedSide : Side;
            var label = activeSide == InboundReportSide.Customer ? "客户退货入库明细汇总表" : "供应商入库明细汇总对账表";
            return HasSearched ? $"{CompanyTitle} · {label}（{_searchedStartDate} 至 {_searchedEndDate}）" : $"{CompanyTitle} · {label}";
        }
    }

    public string ReportMetaLine
    {
        get
        {
            if (!HasSearched) return "尚未生成汇总表";
            var partnerLabel = _searchedSide == InboundReportSide.Customer ? "退货客户" : "对账供应商";
            var partnerVal = string.IsNullOrWhiteSpace(_searchedPartnerName)
                ? (_searchedSide == InboundReportSide.Customer ? "全部客户" : "全部供应商")
                : _searchedPartnerName;
            var scope = InboundReportBuilder.ResolveTypeScopeLabel(_searchedSide, _searchedType);
            return $"{partnerLabel}：{partnerVal}   ｜   类型：{scope}   ｜   统计：{_snapshot.OrderCount} 单 / {_snapshot.MaterialKindCount} 种物料 / {_snapshot.Records.Count} 条明细";
        }
    }

    public string UnpricedAlertText => $"含 {_snapshot.UnpricedLineCount} 项未定价明细（按 0 元计入）";
    public string UnitSummaryText => _snapshot.UnitSummaryText;
    public string TotalAmountText => CanViewPrice ? $"¥{OutboundDomainHelper.FormatMoney3(_snapshot.TotalAmount)}" : string.Empty;
    public string TotalBillableText => CanViewPrice ? $"¥{OutboundDomainHelper.FormatMoney3(_snapshot.TotalBillableAmount)}" : string.Empty;
    public string ChineseUpperText => CanViewPrice ? $"人民币{_snapshot.ChineseUpperAmount}" : string.Empty;

    public InboundReportViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        ILinuxDialogService dialogs,
        IExcelReportExporter excelExporter,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _session = session;
        _dialogs = dialogs;
        _excelExporter = excelExporter;
        _onNotify = onNotify;

        CanViewPrice = PermissionChecker.CanViewInboundPrice(session.Permissions.Buttons);
        var today = BeijingTime.Today;
        _startDateText = BeijingTime.FormatDate(today.AddMonths(-1));
        _endDateText = BeijingTime.FormatDate(today);
    }

    public Task OnNavigatedToAsync(NavigationRequest request) => EnsureOptionsLoadedAsync();
    public Task RefreshPageAsync() => HasSearched ? SearchAsync() : EnsureOptionsLoadedAsync();

    public async Task EnsureOptionsLoadedAsync()
    {
        if (_optionsLoaded) return;
        _optionsLoaded = true;
        var ct = _disposeCts.Token;
        try
        {
            var supTask = _apiClient.GetSuppliersAsync(ct);
            var cusTask = _apiClient.GetCustomersAsync(ct);
            var entTask = _apiClient.GetOperatingEntityOptionsAsync("all", ct);
            await Task.WhenAll(supTask, cusTask, entTask);
            if (ct.IsCancellationRequested) return;

            _allSuppliers = (await supTask).ToList();
            _allCustomers = (await cusTask).ToList();
            ApplyPartnerFilter();

            OperatingEntities.Clear();
            OperatingEntities.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部经营主体", ShortName = "全部经营主体" });
            foreach (var e in await entTask) OperatingEntities.Add(e);
            SelectedOperatingEntity = OperatingEntities[0];
        }
        catch (OperationCanceledException) { _optionsLoaded = false; }
        catch (Exception ex)
        {
            _optionsLoaded = false;
            ErrorMessage = $"加载基础资料失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    partial void OnPartnerSearchKeywordChanged(string value) => ApplyPartnerFilter();

    partial void OnSideChanged(InboundReportSide value)
    {
        OnPropertyChanged(nameof(IsSupplierSide));
        OnPropertyChanged(nameof(IsCustomerSide));
        OnPropertyChanged(nameof(PartnerFilterPlaceholder));
        PartnerSearchKeyword = string.Empty;
        ApplyPartnerFilter();

        _snapshot = InboundReportBuilder.Analyze([]);
        HasSearched = false;
        DisplayRows.Clear();
        NotifySnapshotProperties();
    }

    partial void OnViewModeChanged(InboundReportViewMode value)
    {
        OnPropertyChanged(nameof(IsMaterialMode));
        OnPropertyChanged(nameof(IsOrderMode));
        RebuildDisplayRows();
    }

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(CanExportOrPrint));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void ApplyPartnerFilter()
    {
        var kw = PartnerSearchKeyword?.Trim() ?? string.Empty;

        var prevSupId = SelectedSupplier?.Id;
        FilteredSuppliers.Clear();
        FilteredSuppliers.Add(new SupplierItem { Id = string.Empty, Name = "全部供应商" });
        foreach (var s in _allSuppliers)
        {
            if (string.IsNullOrEmpty(kw) || s.Name.Contains(kw, StringComparison.OrdinalIgnoreCase) || s.Code.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                FilteredSuppliers.Add(s);
            }
        }
        SelectedSupplier = !string.IsNullOrEmpty(prevSupId)
            ? FilteredSuppliers.FirstOrDefault(s => string.Equals(s.Id, prevSupId, StringComparison.Ordinal)) ?? FilteredSuppliers[0]
            : (FilteredSuppliers.Count == 2 && !string.IsNullOrEmpty(kw) ? FilteredSuppliers[1] : FilteredSuppliers[0]);

        var prevCusId = SelectedCustomer?.Id;
        FilteredCustomers.Clear();
        FilteredCustomers.Add(new CustomerItem { Id = string.Empty, Name = "全部退货客户" });
        foreach (var c in _allCustomers)
        {
            if (string.IsNullOrEmpty(kw) || c.Name.Contains(kw, StringComparison.OrdinalIgnoreCase) || c.Code.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                FilteredCustomers.Add(c);
            }
        }
        SelectedCustomer = !string.IsNullOrEmpty(prevCusId)
            ? FilteredCustomers.FirstOrDefault(c => string.Equals(c.Id, prevCusId, StringComparison.Ordinal)) ?? FilteredCustomers[0]
            : (FilteredCustomers.Count == 2 && !string.IsNullOrEmpty(kw) ? FilteredCustomers[1] : FilteredCustomers[0]);
    }

    [RelayCommand] private void SwitchSide(string? side) => Side = string.Equals(side, "customer", StringComparison.OrdinalIgnoreCase) ? InboundReportSide.Customer : InboundReportSide.Supplier;
    [RelayCommand] private void SwitchViewMode(string? mode) => ViewMode = string.Equals(mode, "order", StringComparison.OrdinalIgnoreCase) ? InboundReportViewMode.ByOrder : InboundReportViewMode.ByMaterial;

    [RelayCommand]
    private void ApplyDatePreset(string? preset)
    {
        var today = BeijingTime.Today;
        DateTime s;
        DateTime e;
        switch (preset)
        {
            case "thisMonth":
                s = new DateTime(today.Year, today.Month, 1);
                e = today;
                break;
            case "lastMonth":
                var firstLast = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
                s = firstLast;
                e = firstLast.AddMonths(1).AddDays(-1);
                break;
            default:
                s = today.AddMonths(-1);
                e = today;
                break;
        }
        StartDateText = BeijingTime.FormatDate(s);
        EndDateText = BeijingTime.FormatDate(e);
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        ErrorMessage = string.Empty;
        if (!BeijingTime.TryParseDate(StartDateText?.Trim() ?? string.Empty, out var sDate)
            || !BeijingTime.TryParseDate(EndDateText?.Trim() ?? string.Empty, out var eDate))
        {
            ErrorMessage = "请使用 YYYY-MM-DD 格式填写起止日期。";
            return;
        }
        if (sDate > eDate)
        {
            ErrorMessage = "开始日期不能晚于结束日期。";
            return;
        }

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
        var ct = _searchCts.Token;
        var seq = Interlocked.Increment(ref _searchSeq);

        var startStr = sDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var endStr = eDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var sideVal = Side == InboundReportSide.Customer ? "customer" : "supplier";
        var typeParam = Side == InboundReportSide.Supplier && !string.IsNullOrWhiteSpace(SelectedSupplierType) && SelectedSupplierType != "全部类型"
            ? SelectedSupplierType
            : null;

        IsLoading = true;
        StatusMessage = "正在汇总入库明细数据……";

        try
        {
            var records = await _apiClient.GetInboundSummaryAsync(new InboundSummaryQuery
            {
                Side = sideVal,
                SupplierId = Side == InboundReportSide.Supplier && !string.IsNullOrWhiteSpace(SelectedSupplier?.Id) ? SelectedSupplier.Id : null,
                CustomerId = Side == InboundReportSide.Customer && !string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? SelectedCustomer.Id : null,
                OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                Type = typeParam,
                StartDate = startStr,
                EndDate = endStr
            }, ct);
            if (ct.IsCancellationRequested || seq != _searchSeq) return;

            _searchedSide = Side;
            _searchedPartnerName = Side == InboundReportSide.Customer
                ? (string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? string.Empty : SelectedCustomer!.Name)
                : (string.IsNullOrWhiteSpace(SelectedSupplier?.Id) ? string.Empty : SelectedSupplier!.Name);
            _searchedType = typeParam ?? string.Empty;
            _searchedFilterEntityName = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? string.Empty : SelectedOperatingEntity!.Name;
            _searchedStartDate = startStr;
            _searchedEndDate = endStr;

            _snapshot = InboundReportBuilder.Analyze(records);
            HasSearched = true;
            RebuildDisplayRows();
            NotifySnapshotProperties();

            StatusMessage = HasData
                ? $"已生成入库汇总：{_snapshot.OrderCount} 单 / {_snapshot.MaterialKindCount} 种物料 / {_snapshot.Records.Count} 条明细"
                : "该筛选条件下暂无已核验的入库记录。";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (seq == _searchSeq)
            {
                ErrorMessage = $"生成入库报表失败：{ApiErrorFormatter.Format(ex)}";
                StatusMessage = ErrorMessage;
            }
        }
        finally
        {
            if (seq == _searchSeq) IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task ExportExcelAsync()
    {
        if (!CanExportOrPrint) return;
        var defaultName = InboundReportBuilder.BuildDefaultExcelFileName(_searchedSide, _searchedPartnerName, ViewMode, _searchedStartDate, _searchedEndDate);
        var path = await _dialogs.PickSaveFileAsync("导出入库对账 Excel 报表", defaultName, "xlsx", "Excel 工作簿");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var sheet = InboundReportBuilder.BuildExcelSheet(
                _snapshot,
                _searchedSide,
                ViewMode,
                CompanyTitle,
                _searchedPartnerName,
                _searchedType,
                _searchedStartDate,
                _searchedEndDate,
                CanViewPrice);
            _excelExporter.ExportWorkbook(path, [sheet]);
            _onNotify($"入库报表已导出至：{path}", false);
            await _dialogs.ShowInfoAsync("导出成功", $"Excel 入库对账表已保存至：\n{path}");
        }
        catch (Exception ex)
        {
            await _dialogs.ShowErrorAsync("导出失败", ex.Message);
        }
    }

    [RelayCommand]
    private async Task PrintPreviewAsync()
    {
        if (!CanExportOrPrint) return;
        var doc = InboundReportBuilder.BuildPrintDocument(
            _snapshot,
            _searchedSide,
            ViewMode,
            CompanyTitle,
            _searchedPartnerName,
            _searchedType,
            _searchedStartDate,
            _searchedEndDate,
            CanViewPrice);
        await _dialogs.ShowReportPrintPreviewAsync(doc);
    }

    private void RebuildDisplayRows()
    {
        DisplayRows.Clear();
        foreach (var row in InboundReportBuilder.BuildDisplayRows(_snapshot, ViewMode, CanViewPrice))
        {
            DisplayRows.Add(row);
        }
    }

    private void NotifySnapshotProperties()
    {
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(CanExportOrPrint));
        OnPropertyChanged(nameof(HasUnpricedLines));
        OnPropertyChanged(nameof(CompanyTitle));
        OnPropertyChanged(nameof(ReportHeaderBanner));
        OnPropertyChanged(nameof(ReportMetaLine));
        OnPropertyChanged(nameof(UnpricedAlertText));
        OnPropertyChanged(nameof(UnitSummaryText));
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(TotalBillableText));
        OnPropertyChanged(nameof(ChineseUpperText));
    }

    public void Dispose()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _disposeCts.Cancel();
        _disposeCts.Dispose();
    }
}
