using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Outbound;

public sealed partial class ReviseLineVm : ObservableObject
{
    private readonly Action _onChanged;
    private bool _syncing;

    public int Index { get; }
    public string MaterialId { get; }
    public string Name { get; }
    public string Model { get; }
    public string Specification { get; }
    public decimal Quantity { get; }
    public string Unit { get; }

    [ObservableProperty] private decimal _price;
    [ObservableProperty] private string _priceText = string.Empty;
    [ObservableProperty] private bool _taxIncluded = true;

    public bool HasInvalidPrice { get; private set; }
    public string QuantityDisplay => $"{OutboundDomainHelper.FormatQty(Quantity)} {Unit}";
    public decimal LineAmount => Price * Quantity;
    public string LineAmountText => $"¥{OutboundDomainHelper.FormatMoney3(LineAmount)}";
    public bool IsUnpriced => Price <= 0m;

    public ReviseLineVm(OutboundOrderMaterial material, Action onChanged)
    {
        _onChanged = onChanged;
        Index = material.Index;
        MaterialId = material.MaterialId;
        Name = material.Name;
        Model = material.Model;
        Specification = material.Specification;
        Quantity = material.Quantity;
        Unit = material.Unit;

        _syncing = true;
        _price = material.Price;
        _priceText = material.Price > 0m ? material.Price.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
        _taxIncluded = !string.Equals(material.TaxMode, TaxModes.Excluded, StringComparison.Ordinal);
        _syncing = false;
    }

    public void SetPrice(decimal newPrice)
    {
        _syncing = true;
        HasInvalidPrice = false;
        Price = newPrice;
        PriceText = newPrice.ToString("0.###", CultureInfo.InvariantCulture);
        _syncing = false;
        NotifyComputed();
        _onChanged();
    }

    partial void OnPriceChanged(decimal value)
    {
        if (!_syncing)
        {
            _syncing = true;
            HasInvalidPrice = false;
            PriceText = value.ToString("0.###", CultureInfo.InvariantCulture);
            _syncing = false;
        }
        NotifyComputed();
        _onChanged();
    }

    partial void OnPriceTextChanged(string value)
    {
        if (_syncing) return;
        _syncing = true;
        var trimmed = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            HasInvalidPrice = false;
            Price = 0m;
        }
        else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed))
        {
            HasInvalidPrice = false;
            Price = parsed;
        }
        else
        {
            HasInvalidPrice = true;
        }
        _syncing = false;
        NotifyComputed();
        _onChanged();
    }

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(LineAmount));
        OnPropertyChanged(nameof(LineAmountText));
        OnPropertyChanged(nameof(IsUnpriced));
    }
}

public sealed class HistoricalPriceTagVm
{
    public MaterialPriceItem Raw { get; }
    public bool IsQuote => string.Equals(Raw.SourceType, "material_quote", StringComparison.Ordinal);
    public bool CanDelete => !IsQuote;
    public string DisplayText =>
        $"{(IsQuote ? "[报价定价] " : string.Empty)}¥{OutboundDomainHelper.FormatMoney3(Raw.Price)}（{OutboundDomainHelper.ShortenCustomerName(Raw.CustomerName)}）[{BeijingTime.FormatDate(Raw.Since)}]";

    public HistoricalPriceTagVm(MaterialPriceItem raw) => Raw = raw;
}

/// <summary>
/// 出库单调价（含历史价格查看/删除与一键带入最新报价）ViewModel（对齐 web/src/views/outbound/receipt/components/Revise.vue）。
/// </summary>
public sealed partial class OutboundReviseViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;

    public OutboundOrderItem Order { get; }
    public ObservableCollection<ReviseLineVm> Lines { get; } = [];
    public ObservableCollection<HistoricalPriceTagVm> SelectedMaterialPrices { get; } = [];

    [ObservableProperty] private ReviseLineVm? _selectedLine;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isAutoFilling;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private bool _isLoadingPrices;
    [ObservableProperty] private decimal _initialTotalAmount;
    [ObservableProperty] private string _statusBanner = string.Empty;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"调整出库单单价 · {Order.Code}（{Order.CustomerName}）";
    public decimal TotalAmount => Lines.Sum(l => l.LineAmount);
    public int UnpricedCount => Lines.Count(l => l.IsUnpriced);
    public bool HasUnpriced => UnpricedCount > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasStatusBanner => !string.IsNullOrWhiteSpace(StatusBanner);
    public bool IsBusy => IsLoading || IsAutoFilling || IsSubmitting;
    public bool CanAutoFillQuotes => !IsBusy && UnpricedCount > 0 && !string.IsNullOrWhiteSpace(Order.CustomerId);
    public bool HasSelectedPrices => SelectedMaterialPrices.Count > 0;

    public string InitialTotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(InitialTotalAmount)}";
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalAmount)}";
    public string UnpricedBadgeText => UnpricedCount > 0 ? $"待补价物料：{UnpricedCount} 项" : "全部物料已定价";
    public string PricePanelTitle => SelectedLine is null
        ? "请点击表格中任意物料行查看该客户的历史价格与报价"
        : $"[{SelectedLine.Name} / {SelectedLine.Model}] 历史价格与报价（点击即可填入单价）：";

    public event Action? SavedSucceeded;
    public event Action<string>? PriceHistoryInvalidated;

    public OutboundReviseViewModel(IWmsApiClient apiClient, IDialogService dialogs, OutboundOrderItem order)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Order = order;
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            var mats = await _apiClient.GetOutboundMaterialsAsync(Order.Code);
            Lines.Clear();
            foreach (var m in mats)
            {
                Lines.Add(new ReviseLineVm(m, RecalculateSummary));
            }
            InitialTotalAmount = TotalAmount;
            SelectedLine = Lines.FirstOrDefault();
            RecalculateSummary();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载出库物料失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedLineChanged(ReviseLineVm? value)
    {
        OnPropertyChanged(nameof(PricePanelTitle));
        _ = LoadPricesForSelectedLineAsync(value);
    }

    partial void OnInitialTotalAmountChanged(decimal value) => OnPropertyChanged(nameof(InitialTotalAmountText));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusBannerChanged(string value) => OnPropertyChanged(nameof(HasStatusBanner));
    partial void OnIsLoadingChanged(bool value) => NotifyBusyStates();
    partial void OnIsAutoFillingChanged(bool value) => NotifyBusyStates();
    partial void OnIsSubmittingChanged(bool value) => NotifyBusyStates();

    private void NotifyBusyStates()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanAutoFillQuotes));
    }

    private void RecalculateSummary()
    {
        OnPropertyChanged(nameof(TotalAmount));
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(UnpricedCount));
        OnPropertyChanged(nameof(HasUnpriced));
        OnPropertyChanged(nameof(UnpricedBadgeText));
        OnPropertyChanged(nameof(CanAutoFillQuotes));
    }

    public async Task LoadPricesForSelectedLineAsync(ReviseLineVm? line)
    {
        SelectedMaterialPrices.Clear();
        OnPropertyChanged(nameof(HasSelectedPrices));
        if (line is null || string.IsNullOrWhiteSpace(Order.CustomerId)) return;

        IsLoadingPrices = true;
        try
        {
            var list = await _apiClient.GetMaterialPricesAsync(line.MaterialId, Order.CustomerId);
            if (!ReferenceEquals(SelectedLine, line)) return;
            foreach (var item in OutboundDomainHelper.SortPricesForDisplay(list))
            {
                SelectedMaterialPrices.Add(new HistoricalPriceTagVm(item));
            }
            OnPropertyChanged(nameof(HasSelectedPrices));
        }
        catch
        {
            // 历史价加载失败不打断手工输入
        }
        finally
        {
            IsLoadingPrices = false;
        }
    }

    [RelayCommand]
    private void ApplyHistoricalPrice(HistoricalPriceTagVm? tag)
    {
        if (tag is null || SelectedLine is null) return;
        SelectedLine.SetPrice(tag.Raw.Price);
        StatusBanner = $"已将「{SelectedLine.Name}」单价设为 ¥{OutboundDomainHelper.FormatMoney3(tag.Raw.Price)}。";
    }

    [RelayCommand]
    public async Task DeleteHistoricalPriceAsync(HistoricalPriceTagVm? tag)
    {
        if (tag is null || SelectedLine is null || !tag.CanDelete || string.IsNullOrWhiteSpace(Order.CustomerId)) return;
        var priceStr = OutboundDomainHelper.FormatMoney3(tag.Raw.Price);
        if (!_dialogs.Confirm("删除价格确认", $"确认永久删除物料「{SelectedLine.Name}」的历史单价 ¥{priceStr} 吗？", warning: true))
        {
            return;
        }

        ErrorMessage = string.Empty;
        try
        {
            await _apiClient.DeleteMaterialPriceAsync(SelectedLine.MaterialId, Order.CustomerId, tag.Raw.Price);
            StatusBanner = $"已删除历史单价 ¥{priceStr}。";
            PriceHistoryInvalidated?.Invoke(SelectedLine.MaterialId);
            await LoadPricesForSelectedLineAsync(SelectedLine);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"删除历史单价失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    public async Task<IReadOnlyList<PriceHistoryTagItem>> LoadLinePriceHistoryAsync(
        ReviseLineVm? line,
        CancellationToken ct = default)
    {
        if (line is null || string.IsNullOrWhiteSpace(Order.CustomerId))
        {
            return [];
        }
        var list = await _apiClient.GetMaterialPricesAsync(line.MaterialId, Order.CustomerId, ct);
        return OutboundDomainHelper.SortPricesForDisplay(list)
            .Select(PriceHistoryTagItem.FromMaterialPrice)
            .ToList();
    }

    public void ApplyHistoricalPriceToLine(ReviseLineVm? line, PriceHistoryTagItem? tag)
    {
        if (IsBusy || line is null || tag is null) return;
        line.SetPrice(tag.Price);
        StatusBanner = $"已将「{line.Name}」单价设为 ¥{OutboundDomainHelper.FormatMoney3(tag.Price)}。";
    }

    public async Task<bool> DeleteHistoricalPriceForLineAsync(ReviseLineVm? line, PriceHistoryTagItem? tag)
    {
        if (IsBusy || line is null || tag is null || !tag.CanDelete || string.IsNullOrWhiteSpace(Order.CustomerId))
        {
            return false;
        }
        var customerId = !string.IsNullOrWhiteSpace(tag.PartnerId) ? tag.PartnerId : Order.CustomerId;
        var priceStr = OutboundDomainHelper.FormatMoney3(tag.Price);
        if (!_dialogs.Confirm("删除价格确认", $"确认永久删除物料「{line.Name}」的历史单价 ¥{priceStr} 吗？", warning: true))
        {
            return false;
        }

        ErrorMessage = string.Empty;
        try
        {
            await _apiClient.DeleteMaterialPriceAsync(line.MaterialId, customerId, tag.Price);
            StatusBanner = $"已删除历史单价 ¥{priceStr}。";
            PriceHistoryInvalidated?.Invoke(line.MaterialId);
            if (SelectedLine is not null && string.Equals(SelectedLine.MaterialId, line.MaterialId, StringComparison.Ordinal))
            {
                await LoadPricesForSelectedLineAsync(SelectedLine);
            }
            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"删除历史单价失败：{ApiErrorFormatter.Format(ex)}";
            return false;
        }
    }

    [RelayCommand]
    public async Task ApplyLatestQuotesAsync()
    {
        if (string.IsNullOrWhiteSpace(Order.CustomerId))
        {
            ErrorMessage = "当前单据未关联客户，无法匹配客户报价。";
            return;
        }
        var unpricedRows = Lines.Where(l => l.IsUnpriced).ToList();
        if (unpricedRows.Count == 0)
        {
            StatusBanner = "当前单据没有未定价物料。";
            return;
        }

        IsAutoFilling = true;
        ErrorMessage = string.Empty;
        StatusBanner = string.Empty;
        try
        {
            var uniqueIds = unpricedRows.Select(r => r.MaterialId).Distinct(StringComparer.Ordinal).ToList();
            var priceMap = new Dictionary<string, decimal>(StringComparer.Ordinal);

            var tasks = uniqueIds.Select(async mid =>
            {
                var prices = await _apiClient.GetMaterialPricesAsync(mid, Order.CustomerId);
                var best = OutboundDomainHelper.PickBestQuotePrice(prices);
                return (mid, best?.Price);
            });
            var results = await Task.WhenAll(tasks);
            foreach (var (mid, price) in results)
            {
                if (price is > 0m)
                {
                    priceMap[mid] = price.Value;
                }
            }

            var filledCount = 0;
            var missingLabels = new List<string>();
            foreach (var row in unpricedRows)
            {
                if (priceMap.TryGetValue(row.MaterialId, out var matched) && matched > 0m)
                {
                    row.SetPrice(matched);
                    filledCount++;
                }
                else
                {
                    missingLabels.Add(string.IsNullOrWhiteSpace(row.Model) ? row.Name : row.Model);
                }
            }

            if (filledCount > 0 && missingLabels.Count == 0)
            {
                StatusBanner = $"已带入 {filledCount} 项未定价物料的最新报价，请核对后点击「确定保存」。";
            }
            else if (filledCount > 0)
            {
                StatusBanner = $"已带入 {filledCount} 项报价；仍有 {missingLabels.Count} 项暂无有效报价：{string.Join("、", missingLabels)}";
            }
            else
            {
                ErrorMessage = "未查询到未定价物料的有效客户报价，请先完成报价转定价或手动输入。";
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"获取客户最新报价失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsAutoFilling = false;
        }
    }

    [RelayCommand]
    public async Task SubmitAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;

        if (Lines.Count == 0)
        {
            ErrorMessage = "物料明细为空，无法提交。";
            return;
        }
        var invalidLine = Lines.FirstOrDefault(l => l.HasInvalidPrice);
        if (invalidLine is not null)
        {
            ErrorMessage = $"物料「{invalidLine.Name}」的单价格式无效（仅支持非负数字，禁止逗号等字符）。";
            return;
        }
        if (Lines.Any(l => l.Price < 0m))
        {
            ErrorMessage = "物料单价不能小于 0。";
            return;
        }

        IsSubmitting = true;
        try
        {
            var req = new OutboundOrderReviseRequest
            {
                Code = Order.Code,
                CustomerId = Order.CustomerId,
                MaterialsPrice = Lines.Select(l => new OutboundMaterialPrice
                {
                    MaterialId = l.MaterialId,
                    Price = l.Price,
                    TaxMode = l.TaxIncluded ? TaxModes.Included : TaxModes.Excluded
                }).ToList()
            };
            await _apiClient.ReviseOutboundAsync(req);
            SavedSucceeded?.Invoke();
        }
        catch (ApiTransportException ex)
        {
            ErrorMessage = $"{ex.Message} 请先刷新出库列表核对价格与应收调整流水，避免重复提交。";
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsSubmitting = false;
        }
    }
}
