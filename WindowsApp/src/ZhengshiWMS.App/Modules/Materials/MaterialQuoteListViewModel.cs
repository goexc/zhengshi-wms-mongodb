using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Materials;

public sealed record QuoteFilterOption(string Value, string Label);

public sealed class NewDeliveryRowVm
{
    public NewDeliveryRowVm(NewCustomerMaterialItem item)
    {
        Item = item;
        FirstDeliveryDateText = BeijingTime.FormatDate(item.FirstDeliveryTime);
        FirstQuantityText = item.FirstDeliveryQuantity.ToString("0.###", CultureInfo.InvariantCulture);
        FirstPriceText = item.FirstDeliveryPrice > 0m ? $"¥ {MaterialQuoteCalculator.FormatPrice3(item.FirstDeliveryPrice)}" : "-";
        QuoteStatusLabel = NewDeliveryQuoteStatuses.Label(item.QuoteStatus);
        LatestQuoteNoText = string.IsNullOrWhiteSpace(item.LatestQuoteNo) ? "—" : item.LatestQuoteNo;
        LatestPriceText = item.LatestPrice > 0m ? $"¥ {MaterialQuoteCalculator.FormatPrice3(item.LatestPrice)}" : "-";
        ActionText = string.IsNullOrWhiteSpace(item.LatestQuoteId) ? "新增报价" : "编辑报价";
    }

    public NewCustomerMaterialItem Item { get; }
    public string FirstDeliveryDateText { get; }
    public string CustomerName => Item.CustomerName;
    public string MaterialName => Item.MaterialName;
    public string MaterialModel => Item.MaterialModel;
    public string MaterialSpecification => string.IsNullOrWhiteSpace(Item.MaterialSpecification) ? "—" : Item.MaterialSpecification;
    public string MaterialUnit => string.IsNullOrWhiteSpace(Item.MaterialUnit) ? "-" : Item.MaterialUnit;
    public string FirstDeliveryOrderCode => Item.FirstDeliveryOrderCode;
    public string FirstQuantityText { get; }
    public string FirstPriceText { get; }
    public string QuoteStatus => Item.QuoteStatus;
    public string QuoteStatusLabel { get; }
    public string LatestQuoteNoText { get; }
    public string LatestPriceText { get; }
    public string ActionText { get; }
}

public sealed class MaterialQuoteLedgerRowVm
{
    public MaterialQuoteLedgerRowVm(MaterialQuoteItem item)
    {
        Item = item;
        ModeLabel = MaterialQuoteModes.Label(item.QuoteMode);
        StatusLabel = MaterialQuoteStatuses.Label(item.Status);
        TotalCostText = item.TotalCost > 0m ? $"¥ {MaterialQuoteCalculator.FormatPrice3(item.TotalCost)}" : "-";
        ProfitText = item.ProfitAmount > 0m
            ? $"¥ {MaterialQuoteCalculator.FormatPrice3(item.ProfitAmount)} ({MaterialQuoteCalculator.FractionToPercent(item.ProfitRate):0.###}%)"
            : "-";
        TaxRateText = $"{MaterialQuoteCalculator.FractionToPercent(item.TaxRate):0.###}%";
        FinalPriceText = $"¥ {MaterialQuoteCalculator.FormatPrice3(item.FinalPrice)}";
        SourceStatusText = item.SourceValid ? "有效" : "来源已失效";
        CreatedAtText = BeijingTime.FormatDateTime(item.CreatedAt);
    }

    public MaterialQuoteItem Item { get; }
    public string QuoteNo => Item.QuoteNo;
    public string CustomerName => Item.CustomerName;
    public string MaterialModel => Item.MaterialModel;
    public string MaterialName => Item.MaterialName;
    public string ModeLabel { get; }
    public string StatusLabel { get; }
    public string TotalCostText { get; }
    public string ProfitText { get; }
    public string TaxRateText { get; }
    public string FinalPriceText { get; }
    public string SourceOrderCode => Item.SourceOrderCode;
    public string SourceStatusText { get; }
    public string CreatedAtText { get; }
}

public sealed partial class MaterialQuoteListViewModel : ObservableObject, INavigationAware, INavigationLeaveAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _notify;
    private bool _initialized;
    private CancellationTokenSource? _pollCts;
    private bool _pollInFlight;
    private int _consecutivePollErrors;
    private bool _disposed;

    [ObservableProperty] private int _activeTabIndex;

    // ─── Tab 0: 客户首次交付跟踪 ───
    [ObservableProperty] private bool _isLoadingDeliveries;
    [ObservableProperty] private bool _isExporting;
    [ObservableProperty] private bool _isTriggeringRebuild;
    [ObservableProperty] private string _selectedCustomerId = string.Empty;
    [ObservableProperty] private string _startTime;
    [ObservableProperty] private string _endTime;
    [ObservableProperty] private string _selectedQuoteStatus = string.Empty;
    [ObservableProperty] private string _filterMaterialName = string.Empty;
    [ObservableProperty] private string _filterMaterialModel = string.Empty;
    [ObservableProperty] private int _deliveryPage = 1;
    [ObservableProperty] private int _deliveryPageSize = 10;
    [ObservableProperty] private long _deliveryTotal;
    [ObservableProperty] private string _deliveryHintText = "请先选择客户并点击「查询」，加载该客户在日期范围内的首次交付物料。";
    [ObservableProperty] private MaterialDeliveryRebuildTask? _latestRebuildTask;

    // ─── Tab 1: 报价单台账 ───
    [ObservableProperty] private bool _isLoadingQuotes;
    [ObservableProperty] private string _quoteFilterCustomerId = string.Empty;
    [ObservableProperty] private string _quoteFilterStatus = string.Empty;
    [ObservableProperty] private string _quoteFilterMode = string.Empty;
    [ObservableProperty] private string _quoteFilterMaterialName = string.Empty;
    [ObservableProperty] private string _quoteFilterMaterialModel = string.Empty;
    [ObservableProperty] private int _quotePage = 1;
    [ObservableProperty] private int _quotePageSize = 20;
    [ObservableProperty] private long _quoteTotal;

    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<CustomerItem> CustomersWithAll { get; } = [];
    public ObservableCollection<NewDeliveryRowVm> DeliveryRows { get; } = [];
    public ObservableCollection<MaterialQuoteLedgerRowVm> QuoteRows { get; } = [];

    public IReadOnlyList<QuoteFilterOption> DeliveryStatusOptions { get; } =
    [
        new(string.Empty, "全部状态"),
        new(NewDeliveryQuoteStatuses.Unquoted, "未报价"),
        new(NewDeliveryQuoteStatuses.Quoting, "报价中"),
        new(NewDeliveryQuoteStatuses.Quoted, "已报价"),
        new(NewDeliveryQuoteStatuses.Priced, "已定价"),
    ];

    public IReadOnlyList<QuoteFilterOption> QuoteStatusOptions { get; } =
    [
        new(string.Empty, "全部状态"),
        new(MaterialQuoteStatuses.Draft, "草稿"),
        new(MaterialQuoteStatuses.Quoted, "已报价"),
        new(MaterialQuoteStatuses.Priced, "已定价"),
        new(MaterialQuoteStatuses.Void, "已作废"),
    ];

    public IReadOnlyList<QuoteFilterOption> QuoteModeOptions { get; } =
    [
        new(string.Empty, "全部方式"),
        new(MaterialQuoteModes.Detailed, "详细报价"),
        new(MaterialQuoteModes.Simple, "简单报价"),
    ];

    public bool IsDeliveryTabActive => ActiveTabIndex == 0;
    public bool IsQuoteLedgerTabActive => ActiveTabIndex == 1;
    public bool HasRebuildTask => LatestRebuildTask is not null && !string.IsNullOrWhiteSpace(LatestRebuildTask.Id);
    public bool CanTriggerRebuild => !IsTriggeringRebuild && !RebuildTaskStatuses.IsActive(LatestRebuildTask?.Status);
    public string RebuildTaskButtonText => HasRebuildTask
        ? $"任务状态：{RebuildTaskStatuses.Label(LatestRebuildTask!.Status)}"
        : "查看任务状态";
    public bool IsRebuildTaskRunning => RebuildTaskStatuses.IsActive(LatestRebuildTask?.Status);

    public MaterialQuoteListViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _notify = notify;

        var today = BeijingTime.Today;
        _startTime = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _endTime = BeijingTime.FormatDate(today);
    }

    partial void OnActiveTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsDeliveryTabActive));
        OnPropertyChanged(nameof(IsQuoteLedgerTabActive));
        if (value == 1 && QuoteRows.Count == 0 && !IsLoadingQuotes)
        {
            _ = LoadQuotesAsync(1);
        }
    }

    partial void OnLatestRebuildTaskChanged(MaterialDeliveryRebuildTask? value)
    {
        OnPropertyChanged(nameof(HasRebuildTask));
        OnPropertyChanged(nameof(CanTriggerRebuild));
        OnPropertyChanged(nameof(RebuildTaskButtonText));
        OnPropertyChanged(nameof(IsRebuildTaskRunning));
    }

    partial void OnIsTriggeringRebuildChanged(bool value) => OnPropertyChanged(nameof(CanTriggerRebuild));

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_initialized)
        {
            _initialized = true;
            await LoadCustomersAsync();
            await LoadLatestRebuildTaskAsync(silent: true);
        }
        else if (IsRebuildTaskRunning)
        {
            StartRebuildPolling();
        }
    }

    public void OnNavigatedFrom()
    {
        // 离开报价页面时暂停 3 秒轮询，避免后台跨页静默拉流或弹窗干扰
        StopRebuildPolling();
    }

    public async Task RefreshPageAsync()
    {
        await LoadLatestRebuildTaskAsync(silent: true);
        if (ActiveTabIndex == 0)
        {
            if (!string.IsNullOrWhiteSpace(SelectedCustomerId))
            {
                await LoadDeliveriesAsync(DeliveryPage);
            }
        }
        else
        {
            await LoadQuotesAsync(QuotePage);
        }
    }

    private async Task LoadCustomersAsync()
    {
        try
        {
            var list = await _apiClient.GetCustomersAsync();
            Customers.Clear();
            CustomersWithAll.Clear();
            CustomersWithAll.Add(new CustomerItem { Id = string.Empty, Name = "全部客户" });
            foreach (var c in list)
            {
                Customers.Add(c);
                CustomersWithAll.Add(c);
            }
        }
        catch (Exception ex)
        {
            _notify($"加载客户列表失败：{ApiErrorFormatter.Format(ex)}", true);
        }
    }

    [RelayCommand]
    private void SwitchTab(string? tabIndexStr)
    {
        if (int.TryParse(tabIndexStr, out var idx) && idx is 0 or 1)
        {
            ActiveTabIndex = idx;
        }
    }

    private bool ValidateDeliveryFilters(out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(SelectedCustomerId))
        {
            error = "请先选择客户后再执行查询或导出";
            return false;
        }
        if (!BeijingTime.TryParseDate(StartTime, out var start))
        {
            error = "首次交付开始日期格式必须为 YYYY-MM-DD";
            return false;
        }
        if (!BeijingTime.TryParseDate(EndTime, out var end))
        {
            error = "首次交付结束日期格式必须为 YYYY-MM-DD";
            return false;
        }
        if (start > end)
        {
            error = "开始日期不能晚于结束日期";
            return false;
        }
        return true;
    }

    [RelayCommand]
    public Task QueryDeliveriesAsync() => LoadDeliveriesAsync(1);

    [RelayCommand]
    private void ResetDeliveryFilters()
    {
        var today = BeijingTime.Today;
        SelectedCustomerId = string.Empty;
        StartTime = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        EndTime = BeijingTime.FormatDate(today);
        SelectedQuoteStatus = string.Empty;
        FilterMaterialName = string.Empty;
        FilterMaterialModel = string.Empty;
        DeliveryRows.Clear();
        DeliveryTotal = 0;
        DeliveryPage = 1;
        DeliveryHintText = "筛选条件已重置，请选择客户并点击「查询」。";
    }

    public async Task LoadDeliveriesAsync(int page, bool silentValidation = false)
    {
        if (IsLoadingDeliveries) return;
        if (!ValidateDeliveryFilters(out var err))
        {
            if (!silentValidation)
            {
                _dialogs.ShowWarning("请完善筛选条件", err);
            }
            return;
        }

        IsLoadingDeliveries = true;
        try
        {
            var safePage = Math.Max(1, page);
            var data = await _apiClient.GetNewCustomerMaterialsAsync(new NewCustomerMaterialQuery
            {
                Page = safePage,
                Size = DeliveryPageSize,
                CustomerId = SelectedCustomerId,
                StartTime = StartTime.Trim(),
                EndTime = EndTime.Trim(),
                QuoteStatus = string.IsNullOrWhiteSpace(SelectedQuoteStatus) ? null : SelectedQuoteStatus,
                MaterialName = string.IsNullOrWhiteSpace(FilterMaterialName) ? null : FilterMaterialName.Trim(),
                MaterialModel = string.IsNullOrWhiteSpace(FilterMaterialModel) ? null : FilterMaterialModel.Trim()
            });

            DeliveryPage = safePage;
            DeliveryTotal = data.Total;
            DeliveryRows.Clear();
            foreach (var item in data.List)
            {
                DeliveryRows.Add(new NewDeliveryRowVm(item));
            }
            DeliveryHintText = data.Total == 0
                ? "当前客户在所选日期范围内暂无首次交付物料记录。"
                : $"共查询到 {data.Total} 条首次交付物料记录。";
            _notify($"客户首次交付记录已加载：{data.Total} 条", false);
        }
        catch (Exception ex)
        {
            var msg = ApiErrorFormatter.Format(ex);
            DeliveryHintText = $"查询失败：{msg}";
            _notify(DeliveryHintText, true);
        }
        finally
        {
            IsLoadingDeliveries = false;
        }
    }

    [RelayCommand]
    private async Task ExportDeliveriesCsvAsync()
    {
        if (IsExporting) return;
        if (!ValidateDeliveryFilters(out var err))
        {
            _dialogs.ShowWarning("请完善导出条件", err);
            return;
        }

        IsExporting = true;
        try
        {
            var req = new NewCustomerMaterialExportRequest
            {
                CustomerId = SelectedCustomerId,
                StartTime = StartTime.Trim(),
                EndTime = EndTime.Trim(),
                QuoteStatus = string.IsNullOrWhiteSpace(SelectedQuoteStatus) ? null : SelectedQuoteStatus,
                MaterialName = string.IsNullOrWhiteSpace(FilterMaterialName) ? null : FilterMaterialName.Trim(),
                MaterialModel = string.IsNullOrWhiteSpace(FilterMaterialModel) ? null : FilterMaterialModel.Trim()
            };
            var result = await _apiClient.ExportNewDeliveryQuotesAsync(req);
            var customerName = Customers.FirstOrDefault(c => c.Id == SelectedCustomerId)?.Name ?? "客户";
            var safeCustomer = SanitizeFileNamePart(customerName);
            var fallbackName = $"{safeCustomer}-新增物料报价-{StartTime.Replace("-", "")}至{EndTime.Replace("-", "")}.csv";
            var savePath = _dialogs.PickSaveFile(
                "导出客户新增物料报价 CSV",
                string.IsNullOrWhiteSpace(result.FileName) ? fallbackName : result.FileName,
                "CSV 文件 (*.csv)|*.csv|所有文件 (*.*)|*.*");
            if (string.IsNullOrWhiteSpace(savePath)) return;

            await File.WriteAllBytesAsync(savePath, result.Bytes);
            _notify($"客户新增物料报价已导出至：{savePath}", false);
            _dialogs.ShowInfo("导出成功", $"CSV 报价明细已保存至：\r\n{savePath}");
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("导出失败", ApiErrorFormatter.Format(ex));
        }
        finally
        {
            IsExporting = false;
        }
    }

    [RelayCommand]
    private async Task TriggerRebuildAsync()
    {
        if (!CanTriggerRebuild) return;
        if (!_dialogs.Confirm(
            "重建客户首次交付记录",
            "将根据历史已签收出库单重建客户新增物料首次交付记录，已有报价状态会尽量保留，是否继续？",
            warning: true))
        {
            return;
        }

        IsTriggeringRebuild = true;
        try
        {
            var task = await _apiClient.TriggerMaterialDeliveryRebuildAsync();
            LatestRebuildTask = task;
            _notify($"重建任务已提交：{RebuildTaskStatuses.Label(task.Status)}", false);
            if (RebuildTaskStatuses.IsActive(task.Status))
            {
                StartRebuildPolling();
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("触发重建失败", ApiErrorFormatter.Format(ex));
        }
        finally
        {
            IsTriggeringRebuild = false;
        }
    }

    [RelayCommand]
    private void OpenRebuildTaskDialog()
    {
        _dialogs.ShowRebuildTaskDialog(LatestRebuildTask, refreshed =>
        {
            LatestRebuildTask = refreshed;
            if (RebuildTaskStatuses.IsActive(refreshed?.Status))
            {
                StartRebuildPolling();
            }
            else
            {
                StopRebuildPolling();
            }
        });
    }

    [RelayCommand]
    private async Task OpenQuoteForDeliveryAsync(NewDeliveryRowVm? row)
    {
        if (row is null) return;
        if (_dialogs.ShowMaterialQuoteEditorDialog(row.Item, row.Item.LatestQuoteId))
        {
            await LoadDeliveriesAsync(DeliveryPage);
            if (QuoteRows.Count > 0)
            {
                await LoadQuotesAsync(QuotePage);
            }
        }
    }

    [RelayCommand]
    public Task QueryQuotesAsync() => LoadQuotesAsync(1);

    [RelayCommand]
    private async Task ResetQuoteFiltersAsync()
    {
        QuoteFilterCustomerId = string.Empty;
        QuoteFilterStatus = string.Empty;
        QuoteFilterMode = string.Empty;
        QuoteFilterMaterialName = string.Empty;
        QuoteFilterMaterialModel = string.Empty;
        await LoadQuotesAsync(1);
    }

    public async Task LoadQuotesAsync(int page)
    {
        if (IsLoadingQuotes) return;
        IsLoadingQuotes = true;
        try
        {
            var safePage = Math.Max(1, page);
            var data = await _apiClient.GetMaterialQuotesAsync(new MaterialQuotePageQuery
            {
                Page = safePage,
                Size = QuotePageSize,
                CustomerId = string.IsNullOrWhiteSpace(QuoteFilterCustomerId) ? null : QuoteFilterCustomerId,
                Status = string.IsNullOrWhiteSpace(QuoteFilterStatus) ? null : QuoteFilterStatus,
                QuoteMode = string.IsNullOrWhiteSpace(QuoteFilterMode) ? null : QuoteFilterMode,
                MaterialName = string.IsNullOrWhiteSpace(QuoteFilterMaterialName) ? null : QuoteFilterMaterialName.Trim(),
                MaterialModel = string.IsNullOrWhiteSpace(QuoteFilterMaterialModel) ? null : QuoteFilterMaterialModel.Trim()
            });

            QuotePage = safePage;
            QuoteTotal = data.Total;
            QuoteRows.Clear();
            foreach (var q in data.List)
            {
                QuoteRows.Add(new MaterialQuoteLedgerRowVm(q));
            }
            _notify($"报价单台账已加载：共 {QuoteTotal} 条", false);
        }
        catch (Exception ex)
        {
            _notify($"加载报价单台账失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            IsLoadingQuotes = false;
        }
    }

    [RelayCommand]
    private async Task OpenQuoteFromLedgerAsync(MaterialQuoteLedgerRowVm? row)
    {
        if (row is null) return;
        if (_dialogs.ShowMaterialQuoteEditorDialog(delivery: null, existingQuoteId: row.Item.Id))
        {
            await LoadQuotesAsync(QuotePage);
            if (!string.IsNullOrWhiteSpace(SelectedCustomerId))
            {
                await LoadDeliveriesAsync(DeliveryPage);
            }
        }
    }

    private async Task LoadLatestRebuildTaskAsync(bool silent)
    {
        if (_pollInFlight || _disposed) return;
        _pollInFlight = true;
        try
        {
            var prevActive = RebuildTaskStatuses.IsActive(LatestRebuildTask?.Status);
            var latest = await _apiClient.GetLatestMaterialDeliveryRebuildTaskAsync();
            _consecutivePollErrors = 0;
            LatestRebuildTask = latest;

            var nowActive = RebuildTaskStatuses.IsActive(latest?.Status);
            if (nowActive)
            {
                StartRebuildPolling();
            }
            else
            {
                StopRebuildPolling();
                if (prevActive && string.Equals(latest?.Status, RebuildTaskStatuses.Success, StringComparison.Ordinal))
                {
                    _notify($"首次交付重建任务完成：扫描 {latest!.OrderCount} 张出库单，生成 {latest.DeliveryCount} 条记录", false);
                    if (!string.IsNullOrWhiteSpace(SelectedCustomerId))
                    {
                        await LoadDeliveriesAsync(DeliveryPage, silentValidation: true);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _consecutivePollErrors++;
            if (_consecutivePollErrors >= 3)
            {
                StopRebuildPolling();
            }
            if (!silent)
            {
                _notify($"查询重建任务状态失败：{ApiErrorFormatter.Format(ex)}", true);
            }
        }
        finally
        {
            _pollInFlight = false;
        }
    }

    private void StartRebuildPolling()
    {
        if (_disposed || _pollCts is not null) return;
        _pollCts = new CancellationTokenSource();
        _ = RunRebuildPollLoopAsync(_pollCts.Token);
    }

    private async Task RunRebuildPollLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && !_disposed)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
                if (ct.IsCancellationRequested || _disposed) break;
                await LoadLatestRebuildTaskAsync(silent: true);
            }
        }
        catch (OperationCanceledException)
        {
            // normal stop
        }
    }

    public void StopRebuildPolling()
    {
        if (_pollCts is null) return;
        try
        {
            _pollCts.Cancel();
            _pollCts.Dispose();
        }
        catch
        {
            // ignore disposal race
        }
        _pollCts = null;
    }

    public void Dispose()
    {
        _disposed = true;
        StopRebuildPolling();
    }

    private static string SanitizeFileNamePart(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "客户" : cleaned;
    }
}
