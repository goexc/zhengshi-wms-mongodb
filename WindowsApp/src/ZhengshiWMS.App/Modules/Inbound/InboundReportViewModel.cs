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

/// <summary>
/// 入库报表页（/inbound/report）ViewModel（1:1 对齐 web/src/views/inbound/report/index.vue）。
/// 支持供应商采购/外协 与 客户退货入库双方向对账、按物料/按单据双视图、入开票池统计、
/// 严格 CanViewPrice 权限隔离、ClosedXML 1:1 Excel 导出及 GDI+ A4 横向打印预览。
/// </summary>
public sealed partial class InboundReportViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly UserSession _session;
    private readonly IDialogService _dialogs;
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
    [ObservableProperty] private DateTime? _startDate;
    [ObservableProperty] private DateTime? _endDate;
    [ObservableProperty] private InboundReportViewMode _viewMode = InboundReportViewMode.ByMaterial;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasSearched;
    [ObservableProperty] private string _statusMessage = "请选择对账方向与统计日期后点击「生成汇总表」。";
    [ObservableProperty] private string _errorMessage = string.Empty;

    public bool IsSupplierSide => Side == InboundReportSide.Supplier;
    public bool IsCustomerSide => Side == InboundReportSide.Customer;
    public bool IsMaterialMode => ViewMode == InboundReportViewMode.ByMaterial;
    public bool IsOrderMode => ViewMode == InboundReportViewMode.ByOrder;
    public bool HasData => _snapshot.Records.Count > 0;
    public bool CanExportOrPrint => !IsLoading && HasData;
    public bool HasUnpricedLines => CanViewPrice && _snapshot.UnpricedLineCount > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string PartnerFilterPlaceholder => IsCustomerSide ? "输客户名/编号筛选" : "输供应商名/编号筛选";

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
            return HasSearched
                ? $"{CompanyTitle} · {label}（{_searchedStartDate} 至 {_searchedEndDate}）"
                : $"{CompanyTitle} · {label}";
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

    public int OrderCount => _snapshot.OrderCount;
    public int MaterialKindCount => _snapshot.MaterialKindCount;
    public int UnpricedLineCount => _snapshot.UnpricedLineCount;
    public string UnpricedAlertText => $"含 {UnpricedLineCount} 项未定价明细（按 0 元计入）";
    public string UnitSummaryText => _snapshot.UnitSummaryText;
    public string TotalAmountText => CanViewPrice ? $"¥{OutboundDomainHelper.FormatMoney3(_snapshot.TotalAmount)}" : string.Empty;
    public string TotalBillableText => CanViewPrice ? $"¥{OutboundDomainHelper.FormatMoney3(_snapshot.TotalBillableAmount)}" : string.Empty;
    public string ChineseUpperText => CanViewPrice ? $"人民币{_snapshot.ChineseUpperAmount}" : string.Empty;

    public InboundReportViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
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
        _startDate = today.AddMonths(-1);
        _endDate = today;
    }

    public async Task OnNavigatedToAsync(NavigationRequest request) => await EnsureOptionsLoadedAsync();

    public Task RefreshPageAsync() => HasSearched ? SearchAsync() : EnsureOptionsLoadedAsync();

    public async Task EnsureOptionsLoadedAsync()
    {
        if (_optionsLoaded) return;
        _optionsLoaded = true;
        var ct = _disposeCts.Token;
        try
        {
            var supTask = _apiClient.GetSuppliersAsync(ct: ct);
            var cusTask = _apiClient.GetCustomersAsync(ct: ct);
            var entTask = _apiClient.GetOperatingEntityOptionsAsync("all", ct: ct);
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
        catch (OperationCanceledException)
        {
            _optionsLoaded = false;
        }
        catch (Exception ex)
        {
            _optionsLoaded = false;
            ErrorMessage = $"加载往来单位或经营主体失败：{ApiErrorFormatter.Format(ex)}";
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
            if (string.IsNullOrEmpty(kw)
                || s.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || s.Code.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                FilteredSuppliers.Add(s);
            }
        }
        SelectedSupplier = !string.IsNullOrEmpty(prevSupId)
            ? FilteredSuppliers.FirstOrDefault(s => string.Equals(s.Id, prevSupId, StringComparison.Ordinal)) ?? FilteredSuppliers[0]
            : (FilteredSuppliers.Count == 2 && !string.IsNullOrEmpty(kw) ? FilteredSuppliers[1] : FilteredSuppliers[0]);

        var prevCusId = SelectedCustomer?.Id;
        FilteredCustomers.Clear();
        FilteredCustomers.Add(new CustomerItem { Id = string.Empty, Name = "全部客户" });
        foreach (var c in _allCustomers)
        {
            if (string.IsNullOrEmpty(kw)
                || c.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || c.Code.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                FilteredCustomers.Add(c);
            }
        }
        SelectedCustomer = !string.IsNullOrEmpty(prevCusId)
            ? FilteredCustomers.FirstOrDefault(c => string.Equals(c.Id, prevCusId, StringComparison.Ordinal)) ?? FilteredCustomers[0]
            : (FilteredCustomers.Count == 2 && !string.IsNullOrEmpty(kw) ? FilteredCustomers[1] : FilteredCustomers[0]);
    }

    [RelayCommand]
    private void SwitchSide(string? sideKey)
    {
        Side = string.Equals(sideKey, "customer", StringComparison.OrdinalIgnoreCase)
            ? InboundReportSide.Customer
            : InboundReportSide.Supplier;
    }

    [RelayCommand]
    private void SwitchViewMode(string? modeKey)
    {
        ViewMode = string.Equals(modeKey, "order", StringComparison.OrdinalIgnoreCase)
            ? InboundReportViewMode.ByOrder
            : InboundReportViewMode.ByMaterial;
    }

    [RelayCommand]
    private void ApplyDatePreset(string? presetKey)
    {
        var today = BeijingTime.Today;
        switch (presetKey)
        {
            case "today":
                StartDate = today;
                EndDate = today;
                break;
            case "yesterday":
                var y = today.AddDays(-1);
                StartDate = y;
                EndDate = y;
                break;
            case "this_week":
                var offset = ((int)today.DayOfWeek + 6) % 7;
                StartDate = today.AddDays(-offset);
                EndDate = today;
                break;
            case "this_month":
                StartDate = new DateTime(today.Year, today.Month, 1);
                EndDate = today;
                break;
            case "last_month":
                var first = new DateTime(today.Year, today.Month, 1);
                StartDate = first.AddMonths(-1);
                EndDate = first.AddDays(-1);
                break;
            case "last_30d":
                StartDate = today.AddMonths(-1);
                EndDate = today;
                break;
        }
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        ErrorMessage = string.Empty;
        if (!StartDate.HasValue || !EndDate.HasValue)
        {
            ErrorMessage = "请选择完整的起始日期与截止日期。";
            return;
        }
        var startStr = BeijingTime.FormatDate(StartDate.Value);
        var endStr = BeijingTime.FormatDate(EndDate.Value);
        if (string.CompareOrdinal(startStr, endStr) > 0)
        {
            ErrorMessage = "起始日期不能晚于截止日期。";
            return;
        }

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;
        var seq = ++_searchSeq;

        IsLoading = true;
        StatusMessage = "正在查询入库汇总明细……";
        try
        {
            var sideSnap = Side;
            var supSnap = SelectedSupplier;
            var cusSnap = SelectedCustomer;
            var entSnap = SelectedOperatingEntity;
            var typeVal = sideSnap == InboundReportSide.Customer
                ? InboundTypes.Return
                : (SelectedSupplierType == "全部类型" ? null : SelectedSupplierType);

            var records = await _apiClient.GetInboundSummaryAsync(new InboundSummaryQuery
            {
                Side = sideSnap == InboundReportSide.Customer ? "customer" : "supplier",
                SupplierId = sideSnap == InboundReportSide.Supplier && !string.IsNullOrWhiteSpace(supSnap?.Id) ? supSnap.Id : null,
                CustomerId = sideSnap == InboundReportSide.Customer && !string.IsNullOrWhiteSpace(cusSnap?.Id) ? cusSnap.Id : null,
                OperatingEntityId = string.IsNullOrWhiteSpace(entSnap?.Id) ? null : entSnap.Id,
                Type = typeVal,
                StartDate = startStr,
                EndDate = endStr
            }, ct);

            if (seq != _searchSeq || ct.IsCancellationRequested) return;

            _searchedSide = sideSnap;
            _searchedPartnerName = sideSnap == InboundReportSide.Customer
                ? (string.IsNullOrWhiteSpace(cusSnap?.Id) ? string.Empty : cusSnap.Name)
                : (string.IsNullOrWhiteSpace(supSnap?.Id) ? string.Empty : supSnap.Name);
            _searchedType = typeVal ?? string.Empty;
            _searchedFilterEntityName = string.IsNullOrWhiteSpace(entSnap?.Id) ? string.Empty : entSnap.Name;
            _searchedStartDate = startStr;
            _searchedEndDate = endStr;

            _snapshot = InboundReportBuilder.Analyze(records);
            HasSearched = true;
            RebuildDisplayRows();
            NotifySnapshotProperties();

            StatusMessage = _snapshot.Records.Count == 0
                ? $"所选区间（{startStr} 至 {endStr}）暂无符合条件的入库汇总明细。"
                : (CanViewPrice
                    ? $"已生成入库汇总表：{_snapshot.OrderCount} 单 / {_snapshot.MaterialKindCount} 种物料 / {_snapshot.Records.Count} 条明细，合计 {TotalAmountText}（开票池 {TotalBillableText}）"
                    : $"已生成入库汇总表：{_snapshot.OrderCount} 单 / {_snapshot.MaterialKindCount} 种物料 / {_snapshot.Records.Count} 条明细，合计数量 {UnitSummaryText}");
            _onNotify(StatusMessage, false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (seq == _searchSeq)
            {
                ErrorMessage = $"生成入库汇总失败：{ApiErrorFormatter.Format(ex)}";
                StatusMessage = ErrorMessage;
                _onNotify(ErrorMessage, true);
            }
        }
        finally
        {
            if (seq == _searchSeq) IsLoading = false;
        }
    }

    [RelayCommand]
    public void ExportByOrder() => ExportExcel(InboundReportViewMode.ByOrder);

    [RelayCommand]
    public void ExportByMaterial() => ExportExcel(InboundReportViewMode.ByMaterial);

    private void ExportExcel(InboundReportViewMode mode)
    {
        if (!HasData)
        {
            _dialogs.ShowWarning("暂无可导出数据", "请先查询生成入库汇总表。");
            return;
        }

        var defaultName = InboundReportBuilder.BuildDefaultExcelFileName(_searchedSide, _searchedPartnerName, mode, _searchedStartDate, _searchedEndDate);
        var path = _dialogs.PickSaveFile("导出入库对账 Excel", defaultName, "Excel 工作簿 (*.xlsx)|*.xlsx");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var sheet = InboundReportBuilder.BuildExcelSheet(
                _snapshot, _searchedSide, mode, CompanyTitle, _searchedPartnerName, _searchedType, _searchedStartDate, _searchedEndDate, CanViewPrice);
            _excelExporter.ExportWorkbook(path, [sheet]);
            StatusMessage = $"已成功导出 Excel：{path}";
            _onNotify($"入库报表已导出至 {path}", false);
            _dialogs.ShowInfo("导出成功", $"入库报表已保存至：\r\n{path}");
        }
        catch (Exception ex)
        {
            var msg = $"导出 Excel 失败：{ex.Message}";
            ErrorMessage = msg;
            _dialogs.ShowError("导出失败", msg);
        }
    }

    [RelayCommand]
    public void PrintReport()
    {
        if (!HasData)
        {
            _dialogs.ShowWarning("暂无可打印数据", "请先查询生成入库汇总表。");
            return;
        }
        var doc = InboundReportBuilder.BuildPrintDocument(
            _snapshot, _searchedSide, ViewMode, CompanyTitle, _searchedPartnerName, _searchedType, _searchedStartDate, _searchedEndDate, CanViewPrice);
        _dialogs.ShowReportPrintPreview(doc);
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
        OnPropertyChanged(nameof(OrderCount));
        OnPropertyChanged(nameof(MaterialKindCount));
        OnPropertyChanged(nameof(UnpricedLineCount));
        OnPropertyChanged(nameof(UnpricedAlertText));
        OnPropertyChanged(nameof(UnitSummaryText));
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(TotalBillableText));
        OnPropertyChanged(nameof(ChineseUpperText));
    }

    public void Dispose()
    {
        _disposeCts.Cancel();
        _disposeCts.Dispose();
        _searchCts?.Cancel();
        _searchCts?.Dispose();
    }
}
