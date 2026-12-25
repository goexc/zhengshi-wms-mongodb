using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Outbound;

/// <summary>
/// 出库报表页（/outbound/report）ViewModel：
/// 支持客户/经营主体/日期区间与 6 个快捷预设筛选、按物料/按单据双视图切换、
/// 多单位汇总与人民币大写、ClosedXML 1:1 Excel 导出及 GDI+ A4 横向打印预览。
/// </summary>
public sealed partial class OutboundReportViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly UserSession _session;
    private readonly IDialogService _dialogs;
    private readonly IExcelReportExporter _excelExporter;
    private readonly Action<string, bool> _onNotify;

    private List<CustomerItem> _allCustomers = [];
    private readonly CancellationTokenSource _disposeCts = new();
    private CancellationTokenSource? _searchCts;
    private int _searchSeq;
    private bool _optionsLoaded;

    public bool CanViewPrice { get; }

    private OutboundReportSnapshot _snapshot = OutboundReportBuilder.Analyze([]);
    private string _searchedCustomerName = string.Empty;
    private string _searchedCustomerEntityName = string.Empty;
    private string _searchedFilterEntityName = string.Empty;
    private string _searchedStartDate = string.Empty;
    private string _searchedEndDate = string.Empty;

    public ObservableCollection<CustomerItem> FilteredCustomers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<OutboundReportRowModel> DisplayRows { get; } = [];

    [ObservableProperty] private string _customerSearchKeyword = string.Empty;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private DateTime? _startDate;
    [ObservableProperty] private DateTime? _endDate;
    [ObservableProperty] private OutboundReportViewMode _viewMode = OutboundReportViewMode.ByMaterial;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasSearched;
    [ObservableProperty] private string _statusMessage = "请选择客户与起止日期后点击「生成对账表」。";
    [ObservableProperty] private string _errorMessage = string.Empty;

    public bool IsMaterialMode => ViewMode == OutboundReportViewMode.ByMaterial;
    public bool IsOrderMode => ViewMode == OutboundReportViewMode.ByOrder;
    public bool HasData => _snapshot.Records.Count > 0;
    public bool CanExportOrPrint => !IsLoading && HasData;
    public bool HasUnpricedLines => CanViewPrice && _snapshot.UnpricedLineCount > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string CompanyTitle => OutboundReportBuilder.ResolveCompanyTitle(
        HasSearched ? _searchedFilterEntityName : SelectedOperatingEntity?.Name,
        _snapshot.Records,
        HasSearched ? _searchedCustomerEntityName : SelectedCustomer?.OperatingEntityName,
        _session.CompanyName);

    public string ReportHeaderBanner => HasSearched
        ? $"{CompanyTitle} · 客户出库明细汇总对账表（{_searchedStartDate} 至 {_searchedEndDate}）"
        : $"{CompanyTitle} · 客户出库明细汇总对账表";

    public string ReportCustomerLine => HasSearched
        ? $"对账客户：{(string.IsNullOrWhiteSpace(_searchedCustomerName) ? "-" : _searchedCustomerName)}   ｜   统计：{_snapshot.OrderCount} 单 / {_snapshot.MaterialKindCount} 种物料 / {_snapshot.Records.Count} 条明细"
        : "尚未生成对账单";

    public int OrderCount => _snapshot.OrderCount;
    public int MaterialKindCount => _snapshot.MaterialKindCount;
    public int DetailLineCount => _snapshot.Records.Count;
    public int UnpricedLineCount => _snapshot.UnpricedLineCount;
    public string UnpricedAlertText => $"含 {UnpricedLineCount} 项未定价明细（按 0 元计入）";
    public string UnitSummaryText => _snapshot.UnitSummaryText;
    public string TotalAmountText => CanViewPrice ? $"¥{OutboundDomainHelper.FormatMoney3(_snapshot.TotalAmount)}" : string.Empty;
    public string ChineseUpperText => CanViewPrice ? $"人民币{_snapshot.ChineseUpperAmount}" : string.Empty;

    public OutboundReportViewModel(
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

        CanViewPrice = PermissionChecker.CanViewOutboundPrice(session.Permissions.Buttons);

        var today = BeijingTime.Today;
        _startDate = today.AddMonths(-1);
        _endDate = today;
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        await EnsureOptionsLoadedAsync();
    }

    public Task RefreshPageAsync()
        => HasSearched ? SearchAsync() : EnsureOptionsLoadedAsync();

    public async Task EnsureOptionsLoadedAsync()
    {
        if (_optionsLoaded) return;
        _optionsLoaded = true;
        var ct = _disposeCts.Token;
        try
        {
            var cusTask = _apiClient.GetCustomersAsync(ct: ct);
            var entTask = _apiClient.GetOperatingEntityOptionsAsync("all", ct: ct);
            await Task.WhenAll(cusTask, entTask);
            if (ct.IsCancellationRequested) return;

            _allCustomers = (await cusTask).ToList();
            ApplyCustomerFilter();

            OperatingEntities.Clear();
            OperatingEntities.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部经营主体", ShortName = "全部经营主体" });
            foreach (var e in await entTask)
            {
                OperatingEntities.Add(e);
            }
            SelectedOperatingEntity = OperatingEntities[0];
        }
        catch (OperationCanceledException)
        {
            _optionsLoaded = false;
        }
        catch (Exception ex)
        {
            _optionsLoaded = false;
            ErrorMessage = $"加载客户或经营主体列表失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    partial void OnCustomerSearchKeywordChanged(string value) => ApplyCustomerFilter();

    partial void OnViewModeChanged(OutboundReportViewMode value)
    {
        OnPropertyChanged(nameof(IsMaterialMode));
        OnPropertyChanged(nameof(IsOrderMode));
        RebuildDisplayRows();
    }

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(CanExportOrPrint));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void ApplyCustomerFilter()
    {
        var kw = CustomerSearchKeyword?.Trim() ?? string.Empty;
        var prevId = SelectedCustomer?.Id;

        FilteredCustomers.Clear();
        IEnumerable<CustomerItem> source = _allCustomers;
        if (!string.IsNullOrEmpty(kw))
        {
            source = source.Where(c =>
                c.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || c.Code.Contains(kw, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var c in source)
        {
            FilteredCustomers.Add(c);
        }

        if (!string.IsNullOrEmpty(prevId))
        {
            var stillThere = FilteredCustomers.FirstOrDefault(c => string.Equals(c.Id, prevId, StringComparison.Ordinal));
            if (stillThere is not null)
            {
                SelectedCustomer = stillThere;
            }
        }
        else if (FilteredCustomers.Count == 1 && !string.IsNullOrEmpty(kw))
        {
            SelectedCustomer = FilteredCustomers[0];
        }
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
                var firstOfThisMonth = new DateTime(today.Year, today.Month, 1);
                StartDate = firstOfThisMonth.AddMonths(-1);
                EndDate = firstOfThisMonth.AddDays(-1);
                break;
            case "last_30d":
                StartDate = today.AddMonths(-1);
                EndDate = today;
                break;
        }
    }

    [RelayCommand]
    private void SwitchViewMode(string? modeKey)
    {
        ViewMode = string.Equals(modeKey, "order", StringComparison.OrdinalIgnoreCase)
            ? OutboundReportViewMode.ByOrder
            : OutboundReportViewMode.ByMaterial;
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        ErrorMessage = string.Empty;
        if (SelectedCustomer is null || string.IsNullOrWhiteSpace(SelectedCustomer.Id))
        {
            ErrorMessage = "请先选择要生成对账表的客户。";
            return;
        }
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
        StatusMessage = "正在查询出库汇总明细……";
        try
        {
            var customerSnapshot = SelectedCustomer;
            var entitySnapshot = SelectedOperatingEntity;
            var records = await _apiClient.GetOutboundSummaryAsync(new OutboundSummaryQuery
            {
                CustomerId = customerSnapshot.Id,
                OperatingEntityId = string.IsNullOrWhiteSpace(entitySnapshot?.Id) ? null : entitySnapshot.Id,
                StartDate = startStr,
                EndDate = endStr
            }, ct);

            if (seq != _searchSeq || ct.IsCancellationRequested) return;

            _searchedCustomerName = customerSnapshot.Name;
            _searchedCustomerEntityName = customerSnapshot.OperatingEntityName;
            _searchedFilterEntityName = string.IsNullOrWhiteSpace(entitySnapshot?.Id) ? string.Empty : entitySnapshot.Name;
            _searchedStartDate = startStr;
            _searchedEndDate = endStr;

            _snapshot = OutboundReportBuilder.Analyze(records);
            HasSearched = true;
            RebuildDisplayRows();
            NotifySnapshotProperties();

            StatusMessage = _snapshot.Records.Count == 0
                ? $"客户「{_searchedCustomerName}」在 {startStr} 至 {endStr} 区间暂无已签收出库明细。"
                : (CanViewPrice
                    ? $"已生成对账表：{_snapshot.OrderCount} 单 / {_snapshot.MaterialKindCount} 种物料 / {_snapshot.Records.Count} 条明细，合计 {TotalAmountText}"
                    : $"已生成对账表：{_snapshot.OrderCount} 单 / {_snapshot.MaterialKindCount} 种物料 / {_snapshot.Records.Count} 条明细，总数量 {UnitSummaryText}");
            _onNotify(StatusMessage, false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (seq == _searchSeq)
            {
                ErrorMessage = $"生成对账表失败：{ApiErrorFormatter.Format(ex)}";
                StatusMessage = ErrorMessage;
                _onNotify(ErrorMessage, true);
            }
        }
        finally
        {
            if (seq == _searchSeq)
            {
                IsLoading = false;
            }
        }
    }

    [RelayCommand]
    public void ExportByOrder() => ExportExcel(OutboundReportViewMode.ByOrder);

    [RelayCommand]
    public void ExportByMaterial() => ExportExcel(OutboundReportViewMode.ByMaterial);

    private void ExportExcel(OutboundReportViewMode mode)
    {
        if (!HasData)
        {
            _dialogs.ShowWarning("暂无可导出数据", "请先查询生成出库对账表。");
            return;
        }

        var defaultName = OutboundReportBuilder.BuildDefaultExcelFileName(_searchedCustomerName, mode, _searchedStartDate, _searchedEndDate);
        var path = _dialogs.PickSaveFile("导出出库对账 Excel", defaultName, "Excel 工作簿 (*.xlsx)|*.xlsx");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var sheet = OutboundReportBuilder.BuildExcelSheet(
                _snapshot, mode, CompanyTitle, _searchedCustomerName, _searchedStartDate, _searchedEndDate, CanViewPrice);
            _excelExporter.ExportWorkbook(path, [sheet]);
            StatusMessage = $"已成功导出 Excel：{path}";
            _onNotify($"出库报表已导出至 {path}", false);
            _dialogs.ShowInfo("导出成功", $"出库报表已保存至：\r\n{path}");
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
            _dialogs.ShowWarning("暂无可打印数据", "请先查询生成出库对账表。");
            return;
        }
        var doc = OutboundReportBuilder.BuildPrintDocument(
            _snapshot, ViewMode, CompanyTitle, _searchedCustomerName, _searchedStartDate, _searchedEndDate, CanViewPrice);
        _dialogs.ShowReportPrintPreview(doc);
    }

    private void RebuildDisplayRows()
    {
        DisplayRows.Clear();
        foreach (var row in OutboundReportBuilder.BuildDisplayRows(_snapshot, ViewMode, CanViewPrice))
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
        OnPropertyChanged(nameof(ReportCustomerLine));
        OnPropertyChanged(nameof(OrderCount));
        OnPropertyChanged(nameof(MaterialKindCount));
        OnPropertyChanged(nameof(DetailLineCount));
        OnPropertyChanged(nameof(UnpricedLineCount));
        OnPropertyChanged(nameof(UnpricedAlertText));
        OnPropertyChanged(nameof(UnitSummaryText));
        OnPropertyChanged(nameof(TotalAmountText));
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
