using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Finance;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Materials;

public sealed class NewDeliveryRowVm
{
    public NewCustomerMaterialItem Raw { get; }
    public NewDeliveryRowVm(NewCustomerMaterialItem raw) => Raw = raw;
    public string CustomerName => Raw.CustomerName;
    public string Model => Raw.MaterialModel;
    public string Name => Raw.MaterialName;
    public string Spec => Raw.MaterialSpecification;
    public string FirstDateText => Raw.FirstDeliveryTime > 0 ? BeijingTime.FormatDate(Raw.FirstDeliveryTime) : "—";
    public string FirstOrderCode => Raw.FirstDeliveryOrderCode;
    public string QtyText => $"{OutboundDomainHelper.FormatQty(Raw.FirstDeliveryQuantity)} {Raw.MaterialUnit}".Trim();
    public string LatestPriceText => Raw.LatestPrice > 0m ? $"¥{OutboundDomainHelper.FormatUnitPrice(Raw.LatestPrice)}" : "—";
    public string QuoteStatusLabel => NewDeliveryQuoteStatuses.Label(Raw.QuoteStatus);
    public string LatestQuoteNo => string.IsNullOrWhiteSpace(Raw.LatestQuoteNo) ? "—" : Raw.LatestQuoteNo;
}

public sealed class QuoteRowVm
{
    public MaterialQuoteItem Raw { get; }
    public QuoteRowVm(MaterialQuoteItem raw) => Raw = raw;
    public string QuoteNo => Raw.QuoteNo;
    public string CustomerName => Raw.CustomerName;
    public string MaterialSummary => $"{Raw.MaterialModel} · {Raw.MaterialName}";
    public string ModeLabel => MaterialQuoteModes.Label(Raw.QuoteMode);
    public string StatusLabel => MaterialQuoteStatuses.Label(Raw.Status);
    public string FinalPriceText => $"¥{OutboundDomainHelper.FormatUnitPrice(Raw.FinalPrice)}";
    public string ValidRangeText => Raw.ValidFrom > 0 && Raw.ValidTo > 0
        ? $"{BeijingTime.FormatDate(Raw.ValidFrom)} ~ {BeijingTime.FormatDate(Raw.ValidTo)}"
        : "—";
    public bool CanEdit => string.Equals(Raw.Status, MaterialQuoteStatuses.Draft, StringComparison.OrdinalIgnoreCase);
    public bool CanSubmit => CanEdit;
    public bool CanPrice => string.Equals(Raw.Status, MaterialQuoteStatuses.Quoted, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(Raw.Status, MaterialQuoteStatuses.Submitted, StringComparison.OrdinalIgnoreCase);
    public bool CanVoid => !string.Equals(Raw.Status, MaterialQuoteStatuses.Void, StringComparison.OrdinalIgnoreCase)
                           && !string.Equals(Raw.Status, MaterialQuoteStatuses.Priced, StringComparison.OrdinalIgnoreCase);
}

public sealed partial class MaterialQuoteViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private CancellationTokenSource? _loadCts;
    private bool _optionsLoaded;

    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<NewDeliveryRowVm> Deliveries { get; } = [];
    public ObservableCollection<QuoteRowVm> Quotes { get; } = [];
    public IReadOnlyList<FilterChoice> DeliveryStatusOptions { get; } =
    [
        new("", "全部报价状态"),
        new(NewDeliveryQuoteStatuses.Unquoted, "未报价"),
        new(NewDeliveryQuoteStatuses.Quoting, "报价中"),
        new(NewDeliveryQuoteStatuses.Quoted, "已报价"),
        new(NewDeliveryQuoteStatuses.Priced, "已定价")
    ];
    public IReadOnlyList<FilterChoice> QuoteStatusOptions { get; } =
    [
        new("", "全部状态"),
        new(MaterialQuoteStatuses.Draft, "草稿"),
        new(MaterialQuoteStatuses.Quoted, "已报价"),
        new(MaterialQuoteStatuses.Priced, "已定价"),
        new(MaterialQuoteStatuses.Void, "已作废")
    ];

    [ObservableProperty] private int _activeTab; // 0: 首次交付清单, 1: 报价单列表
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private string _startDateText = BeijingTime.FormatDate(BeijingTime.Today.AddMonths(-3));
    [ObservableProperty] private string _endDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private FilterChoice _selectedDeliveryStatus;
    [ObservableProperty] private FilterChoice _selectedQuoteStatus;
    [ObservableProperty] private string _rebuildTaskStatus = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;

    public bool IsDeliveryTab => ActiveTab == 0;
    public bool IsQuoteTab => ActiveTab == 1;
    public bool HasRebuildStatus => !string.IsNullOrWhiteSpace(RebuildTaskStatus);
    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 条记录 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;

    public MaterialQuoteViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;
        _selectedDeliveryStatus = DeliveryStatusOptions[0];
        _selectedQuoteStatus = QuoteStatusOptions[0];
    }

    partial void OnActiveTabChanged(int value)
    {
        OnPropertyChanged(nameof(IsDeliveryTab));
        OnPropertyChanged(nameof(IsQuoteTab));
    }

    partial void OnRebuildTaskStatusChanged(string value) => OnPropertyChanged(nameof(HasRebuildStatus));

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_optionsLoaded)
        {
            _optionsLoaded = true;
            await LoadCustomersAsync();
            _ = LoadLatestRebuildTaskAsync();
        }
        await LoadAsync();
    }

    public Task RefreshPageAsync() => LoadAsync();

    private async Task LoadCustomersAsync()
    {
        try
        {
            var list = await _apiClient.GetCustomersAsync();
            Customers.Clear();
            Customers.Add(new CustomerItem { Id = string.Empty, Name = "全部客户" });
            foreach (var c in list) Customers.Add(c);
            SelectedCustomer = Customers[0];
        }
        catch { }
    }

    private async Task LoadLatestRebuildTaskAsync()
    {
        try
        {
            var task = await _apiClient.GetLatestMaterialDeliveryRebuildTaskAsync();
            if (task is not null)
            {
                RebuildTaskStatus = $"最近一次首次交付索引重算：{RebuildTaskStatuses.Label(task.Status)}（扫描 {task.OrderCount} 单 / 识别 {task.DeliveryCount} 项）";
            }
        }
        catch { }
    }

    [RelayCommand]
    private async Task SwitchTabAsync(string? idxText)
    {
        if (!int.TryParse(idxText, out var idx)) return;
        ActiveTab = idx;
        CurrentPage = 1;
        await LoadAsync();
    }

    [RelayCommand] private async Task QueryAsync() { CurrentPage = 1; await LoadAsync(); }
    [RelayCommand] private Task PrevPageAsync() { if (!CanPrevPage) return Task.CompletedTask; CurrentPage--; return LoadAsync(); }
    [RelayCommand] private Task NextPageAsync() { if (!CanNextPage) return Task.CompletedTask; CurrentPage++; return LoadAsync(); }

    [RelayCommand]
    private async Task TriggerRebuildAsync()
    {
        if (!await _dialogs.ConfirmAsync("重算客户首次交付索引", "将由后台异步重扫全部出库历史并更新首次交付索引，确定发起重算吗？")) return;
        try
        {
            var task = await _apiClient.TriggerMaterialDeliveryRebuildAsync();
            RebuildTaskStatus = $"已触发重算任务：{RebuildTaskStatuses.Label(task.Status)}";
            _onNotify("已触发首次交付索引重算任务", false);
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("触发失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task ExportDeliveriesAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedCustomer?.Id))
        {
            await _dialogs.ShowWarningAsync("请选择具体客户", "导出新交付报价清单时需要先选定一家客户。");
            return;
        }
        var path = await _dialogs.PickSaveFileAsync("导出客户新交付报价清单", $"新交付报价清单-{SelectedCustomer.Name}.xlsx", "xlsx", "Excel 工作簿");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var bin = await _apiClient.ExportNewDeliveryQuotesAsync(new NewCustomerMaterialExportRequest
            {
                CustomerId = SelectedCustomer.Id,
                StartTime = StartDateText.Trim(),
                EndTime = EndDateText.Trim(),
                QuoteStatus = string.IsNullOrWhiteSpace(SelectedDeliveryStatus?.Value) ? null : SelectedDeliveryStatus.Value,
                MaterialModel = string.IsNullOrWhiteSpace(FilterModel) ? null : FilterModel.Trim()
            });
            await File.WriteAllBytesAsync(path, bin.Bytes);
            _onNotify($"新交付清单已导出至：{path}", false);
            await _dialogs.ShowInfoAsync("导出成功", $"文件已保存至：\n{path}");
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("导出失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task CreateQuoteFromDeliveryAsync(NewDeliveryRowVm? row)
    {
        if (row is null) return;
        if (await _dialogs.ShowMaterialQuoteEditDialogAsync(row.Raw, null))
        {
            _onNotify($"已为 {row.Model} 创建报价草稿", false);
            ActiveTab = 1;
            CurrentPage = 1;
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task EditQuoteAsync(QuoteRowVm? row)
    {
        if (row is null || !row.CanEdit) return;
        if (await _dialogs.ShowMaterialQuoteEditDialogAsync(null, row.Raw))
        {
            _onNotify($"报价单 {row.QuoteNo} 已更新", false);
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task SubmitQuoteAsync(QuoteRowVm? row)
    {
        if (row is null || !row.CanSubmit) return;
        if (!await _dialogs.ConfirmAsync("提交报价单", $"确定正式提交报价单 {row.QuoteNo}（最终价 {row.FinalPriceText}）吗？")) return;
        try
        {
            await _apiClient.SubmitMaterialQuoteAsync(row.Raw.Id);
            _onNotify($"报价单 {row.QuoteNo} 已正式提交", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("提交失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task PriceQuoteAsync(QuoteRowVm? row)
    {
        if (row is null || !row.CanPrice) return;
        var priceText = await _dialogs.PromptTextAsync(
            $"确认定价生效 · {row.QuoteNo}",
            $"请输入最终核定单价（原报价 {row.FinalPriceText}），生效后将自动写入该客户的物料参考价：",
            row.Raw.FinalPrice.ToString("0.####", CultureInfo.InvariantCulture),
            "确认定价生效",
            required: true,
            initialValue: row.Raw.FinalPrice.ToString("0.####", CultureInfo.InvariantCulture));
        if (string.IsNullOrWhiteSpace(priceText)) return;
        if (!MoneyPrecision.TryParseStrictDecimal(priceText.Trim(), out var finalPrice) || finalPrice <= 0m)
        {
            await _dialogs.ShowWarningAsync("单价无效", "最终定价必须为大于 0 的有效数字。");
            return;
        }
        try
        {
            await _apiClient.PriceMaterialQuoteAsync(new MaterialQuotePriceRequest
            {
                Id = row.Raw.Id,
                FinalPrice = finalPrice,
                EffectiveAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            });
            _onNotify($"报价单 {row.QuoteNo} 已定价生效（¥{OutboundDomainHelper.FormatUnitPrice(finalPrice)}）", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("定价失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task ExportQuoteAsync(QuoteRowVm? row)
    {
        if (row is null) return;
        var path = await _dialogs.PickSaveFileAsync("导出报价单 Excel", $"报价单-{row.QuoteNo}.xlsx", "xlsx", "Excel 工作簿");
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var bin = await _apiClient.ExportMaterialQuoteAsync(row.Raw.Id);
            await File.WriteAllBytesAsync(path, bin.Bytes);
            _onNotify($"报价单 {row.QuoteNo} 已导出", false);
            await _dialogs.ShowInfoAsync("导出成功", $"报价单已保存至：\n{path}");
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("导出失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task VoidQuoteAsync(QuoteRowVm? row)
    {
        if (row is null || !row.CanVoid) return;
        if (!await _dialogs.ConfirmAsync("作废报价单", $"确定作废报价单 {row.QuoteNo} 吗？", warning: true)) return;
        try
        {
            await _apiClient.VoidMaterialQuoteAsync(row.Raw.Id);
            _onNotify($"报价单 {row.QuoteNo} 已作废", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("作废失败", ApiErrorFormatter.Format(ex)); }
    }

    private async Task LoadAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsLoading = true;
        try
        {
            if (IsDeliveryTab)
            {
                var data = await _apiClient.GetNewCustomerMaterialsAsync(new NewCustomerMaterialQuery
                {
                    Page = CurrentPage, Size = 20,
                    CustomerId = SelectedCustomer?.Id ?? string.Empty,
                    StartTime = StartDateText.Trim(),
                    EndTime = EndDateText.Trim(),
                    QuoteStatus = string.IsNullOrWhiteSpace(SelectedDeliveryStatus?.Value) ? null : SelectedDeliveryStatus.Value,
                    MaterialModel = string.IsNullOrWhiteSpace(FilterModel) ? null : FilterModel.Trim()
                }, ct);
                if (ct.IsCancellationRequested) return;
                Deliveries.Clear();
                foreach (var d in data.List ?? []) Deliveries.Add(new NewDeliveryRowVm(d));
                TotalCount = data.Total;
            }
            else
            {
                var data = await _apiClient.GetMaterialQuotesAsync(new MaterialQuotePageQuery
                {
                    Page = CurrentPage, Size = 20,
                    CustomerId = string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? null : SelectedCustomer.Id,
                    Status = string.IsNullOrWhiteSpace(SelectedQuoteStatus?.Value) ? null : SelectedQuoteStatus.Value,
                    MaterialModel = string.IsNullOrWhiteSpace(FilterModel) ? null : FilterModel.Trim()
                }, ct);
                if (ct.IsCancellationRequested) return;
                Quotes.Clear();
                foreach (var q in data.List ?? []) Quotes.Add(new QuoteRowVm(q));
                TotalCount = data.Total;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _onNotify($"加载失败：{ApiErrorFormatter.Format(ex)}", true); }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(TotalPages));
                OnPropertyChanged(nameof(PageSummary));
                OnPropertyChanged(nameof(CanPrevPage));
                OnPropertyChanged(nameof(CanNextPage));
            }
        }
    }

    public void Dispose() { _loadCts?.Cancel(); _loadCts?.Dispose(); }
}
