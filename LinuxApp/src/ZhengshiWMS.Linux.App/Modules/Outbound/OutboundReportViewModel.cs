using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

public sealed partial class OutboundReportViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly UserSession _session;
    private readonly ILinuxDialogService _dialogs;
    private readonly IExcelReportExporter _excelExporter;
    private readonly Action<string, bool> _onNotify;

    private List<CustomerItem> _allCustomers = [];
    private readonly CancellationTokenSource _disposeCts = new();
    private CancellationTokenSource? _searchCts;
    private int _searchSeq;
    private bool _optionsLoaded;

    private OutboundReportSnapshot _snapshot = OutboundReportBuilder.Analyze([]);
    private string _searchedCustomerName = string.Empty;
    private string _searchedCustomerEntityName = string.Empty;
    private string _searchedFilterEntityName = string.Empty;
    private string _searchedStartDate = string.Empty;
    private string _searchedEndDate = string.Empty;

    public bool CanViewPrice { get; }
    public ObservableCollection<CustomerItem> FilteredCustomers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<OutboundReportRowModel> DisplayRows { get; } = [];

    [ObservableProperty] private string _customerSearchKeyword = string.Empty;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _startDateText;
    [ObservableProperty] private string _endDateText;
    [ObservableProperty] private OutboundReportViewMode _viewMode = OutboundReportViewMode.ByMaterial;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasSearched;
    [ObservableProperty] private string _statusMessage = "请选择客户与起止日期（YYYY-MM-DD）后点击「生成对账表」。";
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
        ? $"对账客户：{(string.IsNullOrWhiteSpace(_searchedCustomerName) ? "-" : _searchedCustomerName)}   ｜   {_snapshot.OrderCount} 单 / {_snapshot.MaterialKindCount} 种物料 / {_snapshot.Records.Count} 条明细"
        : "尚未生成对账表";

    public string UnpricedAlertText => $"含 {_snapshot.UnpricedLineCount} 项未定价明细（按 0 元计入）";
    public string UnitSummaryText => _snapshot.UnitSummaryText;
    public string TotalAmountText => CanViewPrice ? $"¥{OutboundDomainHelper.FormatMoney3(_snapshot.TotalAmount)}" : string.Empty;
    public string ChineseUpperText => CanViewPrice ? $"人民币{_snapshot.ChineseUpperAmount}" : string.Empty;

    public OutboundReportViewModel(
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

        CanViewPrice = PermissionChecker.CanViewOutboundPrice(session.Permissions.Buttons);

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
            var cusTask = _apiClient.GetCustomersAsync(ct);
            var entTask = _apiClient.GetOperatingEntityOptionsAsync("all", ct);
            await Task.WhenAll(cusTask, entTask);
            if (ct.IsCancellationRequested) return;

            _allCustomers = (await cusTask).ToList();
            ApplyCustomerFilter();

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
            ErrorMessage = $"加载客户/主体列表失败：{ApiErrorFormatter.Format(ex)}";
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

        foreach (var c in _allCustomers)
        {
            if (string.IsNullOrEmpty(kw)
                || c.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || c.Code.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                FilteredCustomers.Add(c);
            }
        }

        if (!string.IsNullOrEmpty(prevId))
        {
            var still = FilteredCustomers.FirstOrDefault(x => x.Id == prevId);
            if (still is not null) SelectedCustomer = still;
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
        DateTime start = today, end = today;
        switch (presetKey)
        {
            case "today":
                break;
            case "yesterday":
                start = end = today.AddDays(-1);
                break;
            case "this_week":
                var offset = ((int)today.DayOfWeek + 6) % 7;
                start = today.AddDays(-offset);
                break;
            case "this_month":
                start = new DateTime(today.Year, today.Month, 1);
                break;
            case "last_month":
                var first = new DateTime(today.Year, today.Month, 1);
                start = first.AddMonths(-1);
                end = first.AddDays(-1);
                break;
            case "last_30d":
                start = today.AddMonths(-1);
                break;
        }
        StartDateText = BeijingTime.FormatDate(start);
        EndDateText = BeijingTime.FormatDate(end);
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
        if (!BeijingTime.TryParseDate(StartDateText?.Trim(), out var sDate)
            || !BeijingTime.TryParseDate(EndDateText?.Trim(), out var eDate))
        {
            ErrorMessage = "请按 YYYY-MM-DD 格式填写有效的起止日期。";
            return;
        }
        var startStr = sDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var endStr = eDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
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
            var customerSnap = SelectedCustomer;
            var entitySnap = SelectedOperatingEntity;
            var records = await _apiClient.GetOutboundSummaryAsync(new OutboundSummaryQuery
            {
                CustomerId = customerSnap.Id,
                OperatingEntityId = string.IsNullOrWhiteSpace(entitySnap?.Id) ? null : entitySnap.Id,
                StartDate = startStr,
                EndDate = endStr
            }, ct);

            if (seq != _searchSeq || ct.IsCancellationRequested) return;

            _searchedCustomerName = customerSnap.Name;
            _searchedCustomerEntityName = customerSnap.OperatingEntityName;
            _searchedFilterEntityName = string.IsNullOrWhiteSpace(entitySnap?.Id) ? string.Empty : entitySnap.Name;
            _searchedStartDate = startStr;
            _searchedEndDate = endStr;

            _snapshot = OutboundReportBuilder.Analyze(records);
            HasSearched = true;
            RebuildDisplayRows();
            NotifySnapshot();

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
            if (seq == _searchSeq) IsLoading = false;
        }
    }

    [RelayCommand]
    private Task ExportByOrderAsync() => ExportExcelAsync(OutboundReportViewMode.ByOrder);

    [RelayCommand]
    private Task ExportByMaterialAsync() => ExportExcelAsync(OutboundReportViewMode.ByMaterial);

    private async Task ExportExcelAsync(OutboundReportViewMode mode)
    {
        if (!HasData)
        {
            await _dialogs.ShowWarningAsync("暂无可导出数据", "请先查询生成出库对账表。");
            return;
        }

        var defaultName = OutboundReportBuilder.BuildDefaultExcelFileName(_searchedCustomerName, mode, _searchedStartDate, _searchedEndDate);
        var path = await _dialogs.PickSaveFileAsync("导出出库对账 Excel", defaultName, "xlsx", "Excel 工作簿");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var sheet = OutboundReportBuilder.BuildExcelSheet(
                _snapshot, mode, CompanyTitle, _searchedCustomerName, _searchedStartDate, _searchedEndDate, CanViewPrice);
            await Task.Run(() => _excelExporter.ExportWorkbook(path, [sheet]));
            StatusMessage = $"已导出 Excel：{path}";
            _onNotify($"出库报表已导出至 {path}", false);
            await _dialogs.ShowInfoAsync("导出成功", $"出库对账表已保存至：\n{path}");
        }
        catch (Exception ex)
        {
            ErrorMessage = $"导出 Excel 失败：{ex.Message}";
            await _dialogs.ShowErrorAsync("导出失败", ErrorMessage);
        }
    }

    [RelayCommand]
    private async Task PrintReportAsync()
    {
        if (!HasData)
        {
            await _dialogs.ShowWarningAsync("暂无可打印数据", "请先查询生成出库对账表。");
            return;
        }
        var doc = OutboundReportBuilder.BuildPrintDocument(
            _snapshot, ViewMode, CompanyTitle, _searchedCustomerName, _searchedStartDate, _searchedEndDate, CanViewPrice);
        await _dialogs.ShowReportPrintPreviewAsync(doc);
    }

    private void RebuildDisplayRows()
    {
        DisplayRows.Clear();
        foreach (var row in OutboundReportBuilder.BuildDisplayRows(_snapshot, ViewMode, CanViewPrice))
        {
            DisplayRows.Add(row);
        }
    }

    private void NotifySnapshot()
    {
        OnPropertyChanged(nameof(HasData));
        OnPropertyChanged(nameof(CanExportOrPrint));
        OnPropertyChanged(nameof(HasUnpricedLines));
        OnPropertyChanged(nameof(CompanyTitle));
        OnPropertyChanged(nameof(ReportHeaderBanner));
        OnPropertyChanged(nameof(ReportCustomerLine));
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
