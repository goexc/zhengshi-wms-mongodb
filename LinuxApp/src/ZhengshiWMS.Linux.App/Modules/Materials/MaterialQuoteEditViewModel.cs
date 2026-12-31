using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Linux.App.Modules.Materials;

public sealed partial class QuoteCostLineVm : ObservableObject
{
    private readonly Action _onChanged;
    public int Index { get; set; }
    public string CategoryCode { get; set; } = "custom";
    public string CategoryName { get; set; } = "自定义费用";
    public bool Custom { get; set; } = true;

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private bool _enabled = true;
    [ObservableProperty] private string _amountText = "0";
    [ObservableProperty] private string _remark = string.Empty;

    public decimal ParsedAmount => MoneyPrecision.TryParseStrictDecimal(AmountText?.Trim() ?? string.Empty, out var v) ? v : 0m;

    public QuoteCostLineVm(string name, decimal amount, bool enabled, Action onChanged, string categoryCode = "custom", string categoryName = "费用项", bool custom = true, string remark = "")
    {
        _onChanged = onChanged;
        _name = name;
        _amountText = amount.ToString("0.####", CultureInfo.InvariantCulture);
        _enabled = enabled;
        CategoryCode = categoryCode;
        CategoryName = categoryName;
        Custom = custom;
        _remark = remark;
    }

    partial void OnEnabledChanged(bool value) => _onChanged();
    partial void OnAmountTextChanged(string value) => _onChanged();
}

public sealed partial class MaterialQuoteEditViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly string? _editingId;
    private readonly string _deliveryId;

    public bool IsEdit => !string.IsNullOrWhiteSpace(_editingId);
    public ObservableCollection<QuoteCostLineVm> CostItems { get; } = [];

    [ObservableProperty] private string _quoteMode = MaterialQuoteModes.Detailed;
    [ObservableProperty] private string _simplePriceText = string.Empty;
    [ObservableProperty] private string _profitAmountText = "0";
    [ObservableProperty] private string _taxRateText = "13";
    [ObservableProperty] private string _validFromText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _validToText = BeijingTime.FormatDate(BeijingTime.Today.AddMonths(3));
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle { get; }
    public string ContextBanner { get; }
    public bool IsDetailedMode => string.Equals(QuoteMode, MaterialQuoteModes.Detailed, StringComparison.Ordinal);
    public bool IsSimpleMode => !IsDetailedMode;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public decimal TotalCost => CostItems.Where(c => c.Enabled).Sum(c => c.ParsedAmount);
    public decimal ProfitAmount => MoneyPrecision.TryParseStrictDecimal(ProfitAmountText?.Trim() ?? string.Empty, out var v) ? v : 0m;
    public decimal TaxRate => MoneyPrecision.TryParseStrictDecimal(TaxRateText?.Trim() ?? string.Empty, out var v) ? v : 0m;
    public decimal SimplePrice => MoneyPrecision.TryParseStrictDecimal(SimplePriceText?.Trim() ?? string.Empty, out var v) ? v : 0m;
    public decimal PreTaxPrice => IsDetailedMode ? TotalCost + ProfitAmount : SimplePrice;
    public decimal TaxAmount => Math.Round(PreTaxPrice * TaxRate / 100m, 4, MidpointRounding.AwayFromZero);
    public decimal ComputedFinalPrice => Math.Round(PreTaxPrice + TaxAmount, 4, MidpointRounding.AwayFromZero);

    public string TotalCostText => $"¥{OutboundDomainHelper.FormatUnitPrice(TotalCost)}";
    public string TaxAmountText => $"¥{OutboundDomainHelper.FormatUnitPrice(TaxAmount)}";
    public string FinalPriceText => $"¥{OutboundDomainHelper.FormatUnitPrice(ComputedFinalPrice)}";

    public event Action<bool>? RequestClose;

    public MaterialQuoteEditViewModel(IWmsApiClient apiClient, NewCustomerMaterialItem delivery)
    {
        _apiClient = apiClient;
        _deliveryId = delivery.Id;
        WindowTitle = $"发起物料报价 · {delivery.MaterialModel}";
        ContextBanner = $"客户：{delivery.CustomerName}   ｜   物料：{delivery.MaterialModel}（{delivery.MaterialName}）   ｜   首次交付单：{delivery.FirstDeliveryOrderCode}";

        CostItems.Add(new QuoteCostLineVm("原材料成本", 0m, true, Recalc, "material", "原材料", custom: false));
        CostItems.Add(new QuoteCostLineVm("机加工/冷镦费", 0m, true, Recalc, "process", "加工费", custom: false));
        CostItems.Add(new QuoteCostLineVm("热处理/表面处理", 0m, true, Recalc, "treatment", "表面处理", custom: false));
        CostItems.Add(new QuoteCostLineVm("包装及运费", 0m, true, Recalc, "logistics", "包装物流", custom: false));
    }

    public MaterialQuoteEditViewModel(IWmsApiClient apiClient, MaterialQuoteItem existing)
    {
        _apiClient = apiClient;
        _editingId = existing.Id;
        _deliveryId = existing.DeliveryId;
        WindowTitle = $"编辑报价单 · {existing.QuoteNo}";
        ContextBanner = $"客户：{existing.CustomerName}   ｜   物料：{existing.MaterialModel}（{existing.MaterialName}）";

        _quoteMode = string.IsNullOrWhiteSpace(existing.QuoteMode) ? MaterialQuoteModes.Detailed : existing.QuoteMode;
        _simplePriceText = existing.SimplePrice > 0m ? existing.SimplePrice.ToString("0.####", CultureInfo.InvariantCulture) : string.Empty;
        _profitAmountText = existing.ProfitAmount.ToString("0.####", CultureInfo.InvariantCulture);
        _taxRateText = existing.TaxRate.ToString("0.##", CultureInfo.InvariantCulture);
        if (existing.ValidFrom > 0) _validFromText = BeijingTime.FormatDate(existing.ValidFrom);
        if (existing.ValidTo > 0) _validToText = BeijingTime.FormatDate(existing.ValidTo);
        _remark = existing.Remark ?? string.Empty;

        foreach (var c in existing.CostItems ?? [])
        {
            CostItems.Add(new QuoteCostLineVm(c.Name, c.Amount, c.Enabled, Recalc, c.CategoryCode, c.CategoryName, c.Custom, c.Remark));
        }
        if (CostItems.Count == 0)
        {
            CostItems.Add(new QuoteCostLineVm("原材料成本", 0m, true, Recalc, "material", "原材料", custom: false));
        }
    }

    partial void OnQuoteModeChanged(string value) { OnPropertyChanged(nameof(IsDetailedMode)); OnPropertyChanged(nameof(IsSimpleMode)); Recalc(); }
    partial void OnSimplePriceTextChanged(string value) => Recalc();
    partial void OnProfitAmountTextChanged(string value) => Recalc();
    partial void OnTaxRateTextChanged(string value) => Recalc();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void Recalc()
    {
        OnPropertyChanged(nameof(TotalCostText));
        OnPropertyChanged(nameof(TaxAmountText));
        OnPropertyChanged(nameof(FinalPriceText));
    }

    [RelayCommand] private void SwitchMode(string? mode) => QuoteMode = string.Equals(mode, MaterialQuoteModes.Simple, StringComparison.Ordinal) ? MaterialQuoteModes.Simple : MaterialQuoteModes.Detailed;
    [RelayCommand] private void AddCostLine() { CostItems.Add(new QuoteCostLineVm("其他费用", 0m, true, Recalc)); Recalc(); }
    [RelayCommand] private void RemoveCostLine(QuoteCostLineVm? line) { if (line is not null) { CostItems.Remove(line); Recalc(); } }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        if (!BeijingTime.TryParseDate(ValidFromText?.Trim() ?? string.Empty, out var vf)
            || !BeijingTime.TryParseDate(ValidToText?.Trim() ?? string.Empty, out var vt))
        {
            ErrorMessage = "有效期起止日期请使用 YYYY-MM-DD 格式。";
            return;
        }
        if (ComputedFinalPrice <= 0m)
        {
            ErrorMessage = "计算出的报价单价必须大于 0。";
            return;
        }

        IsSaving = true;
        try
        {
            var req = new MaterialQuoteSaveRequest
            {
                Id = _editingId,
                DeliveryId = _deliveryId,
                QuoteMode = QuoteMode,
                Currency = "CNY",
                SimplePrice = IsSimpleMode ? SimplePrice : 0m,
                ProfitAmount = IsDetailedMode ? ProfitAmount : 0m,
                TaxRate = TaxRate,
                FinalPrice = ComputedFinalPrice,
                ValidFrom = new DateTimeOffset(vf.Year, vf.Month, vf.Day, 0, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds(),
                ValidTo = new DateTimeOffset(vt.Year, vt.Month, vt.Day, 23, 59, 59, TimeSpan.FromHours(8)).ToUnixTimeSeconds(),
                Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                CostItems = IsDetailedMode
                    ? CostItems.Select((c, i) => new MaterialQuoteCostItem
                    {
                        Index = i + 1,
                        CategoryCode = c.CategoryCode,
                        CategoryName = c.CategoryName,
                        Name = c.Name.Trim(),
                        Enabled = c.Enabled,
                        Custom = c.Custom,
                        Amount = c.ParsedAmount,
                        Remark = c.Remark ?? string.Empty
                    }).ToList()
                    : []
            };
            if (IsEdit) await _apiClient.UpdateMaterialQuoteAsync(req);
            else await _apiClient.AddMaterialQuoteAsync(req);
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) { ErrorMessage = $"保存报价单失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() { if (!IsSaving) RequestClose?.Invoke(false); }
}
