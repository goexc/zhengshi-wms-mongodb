using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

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

    public ReviseLineVm(OutboundOrderMaterial material, int fallbackIdx, Action onChanged)
    {
        _onChanged = onChanged;
        Index = material.Index > 0 ? material.Index : fallbackIdx;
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

    partial void OnPriceTextChanged(string value)
    {
        if (_syncing) return;
        _syncing = true;
        var trimmed = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed)) { HasInvalidPrice = false; Price = 0m; }
        else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed) && parsed >= 0m) { HasInvalidPrice = false; Price = parsed; }
        else { HasInvalidPrice = true; }
        _syncing = false;
        NotifyComputed();
        _onChanged();
    }

    partial void OnTaxIncludedChanged(bool value)
    {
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
        $"{(IsQuote ? "[报价] " : string.Empty)}¥{OutboundDomainHelper.FormatMoney3(Raw.Price)}（{OutboundDomainHelper.ShortenCustomerName(Raw.CustomerName)} · {BeijingTime.FormatDate(Raw.Since)}）";

    public HistoricalPriceTagVm(MaterialPriceItem raw) => Raw = raw;
}

public sealed partial class OutboundReviseViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;

    public OutboundOrderItem Order { get; }
    public ObservableCollection<ReviseLineVm> Lines { get; } = [];
    public ObservableCollection<HistoricalPriceTagVm> SelectedMaterialPrices { get; } = [];

    [ObservableProperty] private ReviseLineVm? _selectedLine;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isAutoFilling;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private decimal _initialTotalAmount;
    [ObservableProperty] private string _statusBanner = string.Empty;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"出库单调价与历史价管理 · {Order.Code}（{Order.CustomerName}）";
    public decimal TotalAmount => Lines.Sum(l => l.LineAmount);
    public int UnpricedCount => Lines.Count(l => l.IsUnpriced);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasStatusBanner => !string.IsNullOrWhiteSpace(StatusBanner);
    public bool IsBusy => IsLoading || IsAutoFilling || IsSubmitting;
    public bool CanAutoFillQuotes => !IsBusy && UnpricedCount > 0 && !string.IsNullOrWhiteSpace(Order.CustomerId);
    public bool HasSelectedPrices => SelectedMaterialPrices.Count > 0;

    public string InitialTotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(InitialTotalAmount)}";
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalAmount)}";
    public string UnpricedBadgeText => UnpricedCount > 0 ? $"待补价：{UnpricedCount} 项" : "全部物料已定价";
    public string PricePanelTitle => SelectedLine is null
        ? "点击下方物料行查看该客户的历史价格与最新报价"
        : $"[{SelectedLine.Name} / {SelectedLine.Model}] 客户历史价格与报价（点击即可填入单价）：";

    public event Action<bool>? RequestClose;

    public OutboundReviseViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, OutboundOrderItem order)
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
            for (var i = 0; i < mats.Count; i++)
            {
                Lines.Add(new ReviseLineVm(mats[i], i + 1, RecalculateSummary));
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
    partial void OnIsLoadingChanged(bool value) => NotifyBusy();
    partial void OnIsAutoFillingChanged(bool value) => NotifyBusy();
    partial void OnIsSubmittingChanged(bool value) => NotifyBusy();

    private void NotifyBusy() { OnPropertyChanged(nameof(IsBusy)); OnPropertyChanged(nameof(CanAutoFillQuotes)); }

    private void RecalculateSummary()
    {
        OnPropertyChanged(nameof(TotalAmount));
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(UnpricedCount));
        OnPropertyChanged(nameof(UnpricedBadgeText));
        OnPropertyChanged(nameof(CanAutoFillQuotes));
    }

    private async Task LoadPricesForSelectedLineAsync(ReviseLineVm? line)
    {
        SelectedMaterialPrices.Clear();
        OnPropertyChanged(nameof(HasSelectedPrices));
        if (line is null || string.IsNullOrWhiteSpace(Order.CustomerId)) return;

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
        catch { }
    }

    [RelayCommand]
    private void SelectLine(ReviseLineVm? line)
    {
        if (line is not null) SelectedLine = line;
    }

    [RelayCommand]
    private void ApplyHistoricalPrice(HistoricalPriceTagVm? tag)
    {
        if (tag is null || SelectedLine is null) return;
        SelectedLine.SetPrice(tag.Raw.Price);
        StatusBanner = $"已将「{SelectedLine.Name}」单价设为 ¥{OutboundDomainHelper.FormatMoney3(tag.Raw.Price)}。";
    }

    [RelayCommand]
    private async Task DeleteHistoricalPriceAsync(HistoricalPriceTagVm? tag)
    {
        if (tag is null || SelectedLine is null || !tag.CanDelete || string.IsNullOrWhiteSpace(Order.CustomerId)) return;
        var priceStr = OutboundDomainHelper.FormatMoney3(tag.Raw.Price);
        if (!await _dialogs.ConfirmAsync("删除历史价格确认", $"确认永久删除物料「{SelectedLine.Name}」的历史单价 ¥{priceStr} 吗？", warning: true))
        {
            return;
        }
        ErrorMessage = string.Empty;
        try
        {
            await _apiClient.DeleteMaterialPriceAsync(SelectedLine.MaterialId, Order.CustomerId, tag.Raw.Price);
            StatusBanner = $"已删除历史单价 ¥{priceStr}。";
            await LoadPricesForSelectedLineAsync(SelectedLine);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"删除历史单价失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    [RelayCommand]
    public async Task ApplyLatestQuotesAsync()
    {
        if (string.IsNullOrWhiteSpace(Order.CustomerId)) { ErrorMessage = "当前单据未关联客户，无法匹配报价。"; return; }
        var unpriced = Lines.Where(l => l.IsUnpriced).ToList();
        if (unpriced.Count == 0) { StatusBanner = "当前单据没有未定价物料。"; return; }

        IsAutoFilling = true;
        ErrorMessage = string.Empty;
        StatusBanner = string.Empty;
        try
        {
            var ids = unpriced.Select(x => x.MaterialId).Distinct(StringComparer.Ordinal).ToList();
            var results = await Task.WhenAll(ids.Select(async mid =>
            {
                var prices = await _apiClient.GetMaterialPricesAsync(mid, Order.CustomerId);
                return (mid, price: OutboundDomainHelper.PickBestQuotePrice(prices)?.Price);
            }));

            var map = results.Where(r => r.price is > 0m).ToDictionary(r => r.mid, r => r.price!.Value, StringComparer.Ordinal);
            var filled = 0;
            foreach (var row in unpriced)
            {
                if (map.TryGetValue(row.MaterialId, out var matched))
                {
                    row.SetPrice(matched);
                    filled++;
                }
            }
            StatusBanner = filled > 0
                ? $"已自动带入 {filled} 项未定价物料的最新有效报价，请核对后点击「确定保存」。"
                : "未查询到未定价物料的有效客户报价，请先完成报价转定价或手动录入。";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"获取客户报价失败：{ApiErrorFormatter.Format(ex)}";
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

        if (Lines.Count == 0) { ErrorMessage = "物料明细为空。"; return; }
        var bad = Lines.FirstOrDefault(l => l.HasInvalidPrice || l.Price < 0m);
        if (bad is not null) { ErrorMessage = $"物料「{bad.Name}」单价格式无效或小于 0。"; return; }

        IsSubmitting = true;
        try
        {
            await _apiClient.ReviseOutboundAsync(new OutboundOrderReviseRequest
            {
                Code = Order.Code,
                CustomerId = Order.CustomerId,
                MaterialsPrice = Lines.Select(l => new OutboundMaterialPrice
                {
                    MaterialId = l.MaterialId,
                    Price = l.Price,
                    TaxMode = l.TaxIncluded ? TaxModes.Included : TaxModes.Excluded
                }).ToList()
            });
            RequestClose?.Invoke(true);
        }
        catch (ApiTransportException ex)
        {
            ErrorMessage = $"{ex.Message} 请先刷新出库列表核对调价结果，避免重复提交。";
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

    [RelayCommand]
    private void Cancel()
    {
        if (!IsBusy) RequestClose?.Invoke(false);
    }
}
