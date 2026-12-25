using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Materials;

public sealed partial class QuoteCostRowVm : ObservableObject
{
    private readonly Action _onChanged;

    [ObservableProperty] private int _index;
    [ObservableProperty] private string _name;
    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _amountText;
    [ObservableProperty] private string _remark;

    public string CategoryCode { get; }
    public string CategoryName { get; }
    public bool Custom { get; }

    public bool HasInvalidAmount
    {
        get
        {
            var trimmed = (AmountText ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed)) return false;
            return !MoneyPrecision.TryParseStrictDecimal(trimmed, out _);
        }
    }

    public decimal ParsedAmount =>
        MoneyPrecision.TryParseStrictDecimal(AmountText, out var val) && val > 0m
            ? MaterialQuoteCalculator.RoundMoney(val)
            : 0m;

    public QuoteCostRowVm(MaterialQuoteCostItem item, Action onChanged)
    {
        _onChanged = onChanged;
        CategoryCode = item.CategoryCode;
        CategoryName = item.CategoryName;
        Custom = item.Custom;
        _index = item.Index;
        _name = item.Name;
        _enabled = item.Enabled;
        _amountText = item.Amount > 0m ? item.Amount.ToString("0.####", CultureInfo.InvariantCulture) : "0";
        _remark = item.Remark;
    }

    partial void OnEnabledChanged(bool value) => _onChanged();
    partial void OnAmountTextChanged(string value) => _onChanged();
    partial void OnNameChanged(string value) => _onChanged();
    partial void OnRemarkChanged(string value) => _onChanged();

    public MaterialQuoteCostItem ToContract() => new()
    {
        Index = Index,
        CategoryCode = CategoryCode,
        CategoryName = CategoryName,
        Name = Name?.Trim() ?? string.Empty,
        Enabled = Enabled,
        Custom = Custom,
        Amount = ParsedAmount,
        Remark = Remark?.Trim() ?? string.Empty
    };
}

public sealed partial class QuoteCostGroupVm : ObservableObject
{
    private readonly Action _onChanged;

    public string CategoryCode { get; }
    public string CategoryName { get; }
    public ObservableCollection<QuoteCostRowVm> Items { get; } = [];

    [ObservableProperty] private decimal _subtotal;
    [ObservableProperty] private int _enabledCount;

    public string SubtotalText => $"¥ {MaterialQuoteCalculator.FormatPrice3(Subtotal)}";
    public string CountText => $"已启用 {EnabledCount} / {Items.Count}";

    public QuoteCostGroupVm(MaterialQuoteCategoryDef def, Action onChanged)
    {
        CategoryCode = def.Code;
        CategoryName = def.Name;
        _onChanged = onChanged;
    }

    public void AddRow(MaterialQuoteCostItem item)
    {
        Items.Add(new QuoteCostRowVm(item, () =>
        {
            Recalculate();
            _onChanged();
        }));
        Reindex();
        Recalculate();
    }

    public void AddCustomRow()
    {
        var item = new MaterialQuoteCostItem
        {
            Index = Items.Count + 1,
            CategoryCode = CategoryCode,
            CategoryName = CategoryName,
            Name = $"自定义{CategoryName}",
            Enabled = true,
            Custom = true,
            Amount = 0m,
            Remark = string.Empty
        };
        AddRow(item);
        _onChanged();
    }

    public void RemoveRow(QuoteCostRowVm row)
    {
        if (Items.Remove(row))
        {
            Reindex();
            Recalculate();
            _onChanged();
        }
    }

    public void Reindex()
    {
        for (var i = 0; i < Items.Count; i++)
        {
            Items[i].Index = i + 1;
        }
    }

    public void Recalculate()
    {
        EnabledCount = Items.Count(x => x.Enabled);
        Subtotal = MaterialQuoteCalculator.RoundMoney(Items.Where(x => x.Enabled).Sum(x => x.ParsedAmount));
        OnPropertyChanged(nameof(SubtotalText));
        OnPropertyChanged(nameof(CountText));
    }
}

public sealed partial class MaterialQuoteEditorViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly string _deliveryId;
    private readonly string? _initialQuoteId;
    private bool _loadFailed;
    private bool _isDirty;
    private bool _applyingQuote;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _statusMessage = string.Empty;

    [ObservableProperty] private string _quoteId = string.Empty;
    [ObservableProperty] private string _quoteNo = "尚未生成";
    [ObservableProperty] private string _status = MaterialQuoteStatuses.Draft;
    [ObservableProperty] private string _customerName = string.Empty;
    [ObservableProperty] private string _materialSummary = string.Empty;
    [ObservableProperty] private string _sourceOrderCode = string.Empty;
    [ObservableProperty] private bool _sourceValid = true;
    [ObservableProperty] private string _sourceInvalidReason = string.Empty;

    [ObservableProperty] private bool _isDetailedMode = true;
    [ObservableProperty] private string _currency = "CNY";
    [ObservableProperty] private string _simplePriceText = string.Empty;
    [ObservableProperty] private string _profitAmountText = "0";
    [ObservableProperty] private string _taxRatePercentText = "13";
    [ObservableProperty] private string _manualFinalPriceText = "0";
    [ObservableProperty] private string _validFromDate = string.Empty;
    [ObservableProperty] private string _validToDate = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;

    // 实时测算展示字段
    [ObservableProperty] private decimal _totalCost;
    [ObservableProperty] private decimal _profitRatePercent;
    [ObservableProperty] private decimal _baseWithoutTax;
    [ObservableProperty] private decimal _taxAmount;
    [ObservableProperty] private decimal _computedFinalPrice;
    [ObservableProperty] private decimal _effectiveFinalPrice;

    public ObservableCollection<QuoteCostGroupVm> CostGroups { get; } = [];

    public bool HasChanges { get; private set; }
    public bool IsSimpleMode => !IsDetailedMode;
    public bool IsEditable => !string.Equals(Status, MaterialQuoteStatuses.Priced, StringComparison.Ordinal)
                              && !string.Equals(Status, MaterialQuoteStatuses.Void, StringComparison.Ordinal)
                              && SourceValid
                              && !_loadFailed;
    public bool CanVoid => !string.IsNullOrWhiteSpace(QuoteId) && IsEditable;
    public bool CanExport => !string.IsNullOrWhiteSpace(QuoteId) || IsEditable;
    public bool CanConvertToPrice => !string.IsNullOrWhiteSpace(QuoteId)
                                     && string.Equals(Status, MaterialQuoteStatuses.Quoted, StringComparison.Ordinal)
                                     && SourceValid
                                     && !_loadFailed;
    public bool ShowSourceInvalidWarning => !SourceValid;
    public string StatusLabel => MaterialQuoteStatuses.Label(Status);
    public string WindowTitle => string.IsNullOrWhiteSpace(QuoteId) ? "新增客户物料报价" : $"物料报价单 · {QuoteNo}";
    public string TotalCostText => $"¥ {MaterialQuoteCalculator.FormatPrice3(TotalCost)}";
    public string ProfitRateText => $"{ProfitRatePercent:0.000}%";
    public string BaseWithoutTaxText => $"¥ {MaterialQuoteCalculator.FormatPrice3(BaseWithoutTax)}";
    public string TaxAmountText => $"¥ {MaterialQuoteCalculator.FormatPrice3(TaxAmount)}";
    public string ComputedFinalPriceText => $"¥ {MaterialQuoteCalculator.FormatPrice3(ComputedFinalPrice)}";
    public string EffectiveFinalPriceText => $"¥ {MaterialQuoteCalculator.FormatPrice3(EffectiveFinalPrice)}";

    public event Action<bool>? CloseRequested;

    public MaterialQuoteEditorViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        NewCustomerMaterialItem? delivery,
        string? existingQuoteId)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _deliveryId = delivery?.Id ?? string.Empty;
        _initialQuoteId = string.IsNullOrWhiteSpace(existingQuoteId) ? delivery?.LatestQuoteId : existingQuoteId;

        if (delivery is not null)
        {
            CustomerName = delivery.CustomerName;
            MaterialSummary = $"{delivery.MaterialName}（型号：{delivery.MaterialModel} ｜ 规格：{delivery.MaterialSpecification} ｜ 单位：{delivery.MaterialUnit}）";
            SourceOrderCode = delivery.FirstDeliveryOrderCode;
        }

        LoadCostGroups(MaterialQuoteCalculator.BuildDefaultCostItems());
        RecalculateSummary();
    }

    partial void OnIsDetailedModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSimpleMode));
        MarkDirty();
        RecalculateSummary();
    }

    partial void OnSimplePriceTextChanged(string value) { MarkDirty(); RecalculateSummary(); }
    partial void OnProfitAmountTextChanged(string value) { MarkDirty(); RecalculateSummary(); }
    partial void OnTaxRatePercentTextChanged(string value) { MarkDirty(); RecalculateSummary(); }
    partial void OnManualFinalPriceTextChanged(string value) { MarkDirty(); RecalculateSummary(); }
    partial void OnCurrencyChanged(string value) => MarkDirty();
    partial void OnValidFromDateChanged(string value) => MarkDirty();
    partial void OnValidToDateChanged(string value) => MarkDirty();
    partial void OnRemarkChanged(string value) => MarkDirty();

    partial void OnQuoteIdChanged(string value) => NotifyLifecycleProperties();
    partial void OnQuoteNoChanged(string value) => NotifyLifecycleProperties();
    partial void OnStatusChanged(string value) => NotifyLifecycleProperties();
    partial void OnSourceValidChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowSourceInvalidWarning));
        NotifyLifecycleProperties();
    }

    private void MarkDirty()
    {
        if (!_applyingQuote)
        {
            _isDirty = true;
        }
    }

    private void NotifyLifecycleProperties()
    {
        OnPropertyChanged(nameof(IsEditable));
        OnPropertyChanged(nameof(CanVoid));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanConvertToPrice));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(WindowTitle));
    }

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(_initialQuoteId))
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            var quote = await _apiClient.GetMaterialQuoteInfoAsync(_initialQuoteId);
            _loadFailed = false;
            ApplyQuote(quote);
        }
        catch (Exception ex)
        {
            _loadFailed = true;
            NotifyLifecycleProperties();
            ErrorMessage = $"加载报价单失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyQuote(MaterialQuoteItem quote)
    {
        _applyingQuote = true;
        try
        {
            QuoteId = quote.Id;
            if (!string.IsNullOrWhiteSpace(quote.DeliveryId)) _loadedDeliveryId = quote.DeliveryId;
            QuoteNo = string.IsNullOrWhiteSpace(quote.QuoteNo) ? "尚未生成" : quote.QuoteNo;
            Status = string.IsNullOrWhiteSpace(quote.Status) ? MaterialQuoteStatuses.Draft : quote.Status;
            if (!string.IsNullOrWhiteSpace(quote.CustomerName)) CustomerName = quote.CustomerName;
            if (!string.IsNullOrWhiteSpace(quote.MaterialName))
            {
                MaterialSummary = $"{quote.MaterialName}（型号：{quote.MaterialModel} ｜ 规格：{quote.MaterialSpecification} ｜ 单位：{quote.MaterialUnit}）";
            }
            if (!string.IsNullOrWhiteSpace(quote.SourceOrderCode)) SourceOrderCode = quote.SourceOrderCode;
            SourceValid = quote.SourceValid;
            SourceInvalidReason = quote.SourceInvalidReason;

            IsDetailedMode = !string.Equals(quote.QuoteMode, MaterialQuoteModes.Simple, StringComparison.Ordinal);
            Currency = string.IsNullOrWhiteSpace(quote.Currency) ? "CNY" : quote.Currency;

            var normalizedItems = MaterialQuoteCalculator.NormalizeCostItems(quote.CostItems);
            LoadCostGroups(normalizedItems);

            SimplePriceText = quote.SimplePrice > 0m
                ? quote.SimplePrice.ToString("0.####", CultureInfo.InvariantCulture)
                : string.Empty;
            var resolvedProfit = MaterialQuoteCalculator.ResolveInitialProfitAmount(quote.TotalCost, quote.ProfitAmount, quote.ProfitRate);
            ProfitAmountText = resolvedProfit.ToString("0.####", CultureInfo.InvariantCulture);
            TaxRatePercentText = MaterialQuoteCalculator.FractionToPercent(quote.TaxRate).ToString("0.###", CultureInfo.InvariantCulture);

            // 若后端最终报价与按当前成本/利润/税率测算值一致，则回显为 0（自动随测算联动），防止后续修改成本或税率时被旧覆盖值锁死
            var autoSummary = MaterialQuoteCalculator.Calculate(
                IsDetailedMode ? MaterialQuoteModes.Detailed : MaterialQuoteModes.Simple,
                normalizedItems,
                quote.SimplePrice,
                resolvedProfit,
                quote.TaxRate,
                manualFinalPrice: 0m);
            ManualFinalPriceText = quote.FinalPrice <= 0m || Math.Abs(quote.FinalPrice - autoSummary.ComputedFinalPrice) < 0.0005m
                ? "0"
                : quote.FinalPrice.ToString("0.####", CultureInfo.InvariantCulture);

            ValidFromDate = quote.ValidFrom > 0 ? BeijingTime.FormatDate(quote.ValidFrom) : string.Empty;
            ValidToDate = quote.ValidTo > 0 ? BeijingTime.FormatDate(quote.ValidTo) : string.Empty;
            Remark = quote.Remark;
            _isDirty = false;
        }
        finally
        {
            _applyingQuote = false;
        }

        RecalculateSummary();
    }

    private void LoadCostGroups(List<MaterialQuoteCostItem> items)
    {
        CostGroups.Clear();
        var byCode = new Dictionary<string, QuoteCostGroupVm>(StringComparer.Ordinal);
        foreach (var cat in MaterialQuoteCalculator.Categories)
        {
            var g = new QuoteCostGroupVm(cat, () =>
            {
                MarkDirty();
                RecalculateSummary();
            });
            CostGroups.Add(g);
            byCode[cat.Code] = g;
        }

        foreach (var item in items)
        {
            var code = MaterialQuoteCalculator.NormalizeCategoryCode(item.CategoryCode);
            byCode[code].AddRow(item);
        }
    }

    [RelayCommand]
    private void SetQuoteMode(string? mode)
    {
        if (!IsEditable) return;
        IsDetailedMode = !string.Equals(mode, MaterialQuoteModes.Simple, StringComparison.Ordinal);
    }

    [RelayCommand]
    private void ApplyTaxPreset(string? percentStr)
    {
        if (!IsEditable || string.IsNullOrWhiteSpace(percentStr)) return;
        TaxRatePercentText = percentStr.Trim();
    }

    [RelayCommand]
    private void AddCustomCostRow(QuoteCostGroupVm? group)
    {
        if (!IsEditable || group is null) return;
        group.AddCustomRow();
    }

    [RelayCommand]
    private void RemoveCostRow(QuoteCostRowVm? row)
    {
        if (!IsEditable || row is null) return;
        var group = CostGroups.FirstOrDefault(g => g.CategoryCode == row.CategoryCode);
        group?.RemoveRow(row);
    }

    [RelayCommand]
    private void ClearManualFinalPrice()
    {
        if (!IsEditable) return;
        ManualFinalPriceText = "0";
    }

    private void RecalculateSummary()
    {
        var allItems = CostGroups.SelectMany(g => g.Items).Select(r => r.ToContract()).ToList();
        var simple = ParseNonNegative(SimplePriceText);
        var profit = ParseNonNegative(ProfitAmountText);
        var taxRateFraction = MaterialQuoteCalculator.PercentToFraction(ParseNonNegative(TaxRatePercentText));
        var manualFinal = ParseNonNegative(ManualFinalPriceText);

        var summary = MaterialQuoteCalculator.Calculate(
            IsDetailedMode ? MaterialQuoteModes.Detailed : MaterialQuoteModes.Simple,
            allItems,
            simple,
            profit,
            taxRateFraction,
            manualFinal);

        TotalCost = summary.TotalCost;
        ProfitRatePercent = MaterialQuoteCalculator.FractionToPercent(summary.ProfitRate);
        BaseWithoutTax = summary.BaseWithoutTax;
        TaxAmount = summary.TaxAmount;
        ComputedFinalPrice = summary.ComputedFinalPrice;
        EffectiveFinalPrice = summary.EffectiveFinalPrice;

        OnPropertyChanged(nameof(TotalCostText));
        OnPropertyChanged(nameof(ProfitRateText));
        OnPropertyChanged(nameof(BaseWithoutTaxText));
        OnPropertyChanged(nameof(TaxAmountText));
        OnPropertyChanged(nameof(ComputedFinalPriceText));
        OnPropertyChanged(nameof(EffectiveFinalPriceText));
    }

    private MaterialQuoteSaveRequest? BuildSaveRequest(out string? error)
    {
        error = null;
        var resolvedDeliveryId = _deliveryId;
        if (string.IsNullOrWhiteSpace(resolvedDeliveryId) && !string.IsNullOrWhiteSpace(QuoteId))
        {
            // 若从报价台账打开，需在 ApplyQuote 时保留 deliveryId；通过字段读取
            resolvedDeliveryId = _loadedDeliveryId;
        }

        if (!TryParseOptionalDateUnix(ValidFromDate, endOfDay: false, out var validFromUnix, out var dateErr))
        {
            error = $"有效开始日期无效：{dateErr}";
            return null;
        }
        if (!TryParseOptionalDateUnix(ValidToDate, endOfDay: true, out var validToUnix, out dateErr))
        {
            error = $"有效结束日期无效：{dateErr}";
            return null;
        }

        if (!TryParseNonNegativeInput(TaxRatePercentText, out var taxPercent) || taxPercent > 100m)
        {
            error = "税率必须为 0 ~ 100 之间的合法数字（禁止逗号等字符）";
            return null;
        }
        if (!TryParseNonNegativeInput(ManualFinalPriceText, out var manualFinal))
        {
            error = "最终报价覆盖金额格式无效（仅支持非负数字，填 0 表示自动测算）";
            return null;
        }

        decimal simplePrice = 0m;
        decimal profitAmount = 0m;
        if (IsDetailedMode)
        {
            if (!TryParseNonNegativeInput(ProfitAmountText, out profitAmount))
            {
                error = "利润金额格式无效（仅支持非负数字）";
                return null;
            }
            foreach (var row in CostGroups.SelectMany(g => g.Items))
            {
                if (row.Enabled && row.HasInvalidAmount)
                {
                    error = $"「{row.CategoryName}」中「{row.Name}」的成本金额格式无效（仅支持非负数字）";
                    return null;
                }
            }
        }
        else
        {
            if (!TryParseNonNegativeInput(SimplePriceText, out simplePrice))
            {
                error = "简单报价单价格式无效（仅支持大于 0 的数字）";
                return null;
            }
        }

        var taxFraction = MaterialQuoteCalculator.PercentToFraction(taxPercent);

        var req = new MaterialQuoteSaveRequest
        {
            Id = string.IsNullOrWhiteSpace(QuoteId) ? null : QuoteId,
            DeliveryId = resolvedDeliveryId,
            QuoteMode = IsDetailedMode ? MaterialQuoteModes.Detailed : MaterialQuoteModes.Simple,
            Currency = string.IsNullOrWhiteSpace(Currency) ? "CNY" : Currency.Trim(),
            CostItems = IsDetailedMode ? CostGroups.SelectMany(g => g.Items).Select(r => r.ToContract()).ToList() : [],
            SimplePrice = IsDetailedMode ? 0m : MaterialQuoteCalculator.RoundMoney(simplePrice),
            ProfitAmount = IsDetailedMode ? MaterialQuoteCalculator.RoundMoney(profitAmount) : 0m,
            TaxRate = taxFraction,
            FinalPrice = MaterialQuoteCalculator.RoundMoney(manualFinal),
            ValidFrom = validFromUnix,
            ValidTo = validToUnix,
            Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
        };

        error = MaterialQuoteCalculator.ValidateQuoteSave(req);
        return error is null ? req : null;
    }

    private string _loadedDeliveryId = string.Empty;

    public void SetFallbackDeliveryId(string deliveryId) => _loadedDeliveryId = deliveryId;

    private async Task<MaterialQuoteItem?> SaveDraftCoreAsync()
    {
        var req = BuildSaveRequest(out var err);
        if (req is null)
        {
            ErrorMessage = err ?? "请检查报价单输入项";
            return null;
        }

        var saved = string.IsNullOrWhiteSpace(QuoteId)
            ? await _apiClient.AddMaterialQuoteAsync(req)
            : await _apiClient.UpdateMaterialQuoteAsync(req);

        _loadedDeliveryId = string.IsNullOrWhiteSpace(saved.DeliveryId) ? _loadedDeliveryId : saved.DeliveryId;
        ApplyQuote(saved);
        HasChanges = true;
        return saved;
    }

    [RelayCommand]
    private async Task SaveDraftAsync()
    {
        if (IsBusy || !IsEditable) return;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        IsBusy = true;
        try
        {
            var saved = await SaveDraftCoreAsync();
            if (saved is not null)
            {
                StatusMessage = $"报价草稿 {saved.QuoteNo} 已保存";
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SubmitQuoteAsync()
    {
        if (IsBusy || !IsEditable) return;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        IsBusy = true;
        try
        {
            var saved = await SaveDraftCoreAsync();
            if (saved is null || string.IsNullOrWhiteSpace(saved.Id)) return;

            var submitted = await _apiClient.SubmitMaterialQuoteAsync(saved.Id);
            ApplyQuote(submitted);
            HasChanges = true;
            StatusMessage = $"报价单 {submitted.QuoteNo} 已提交（状态：已报价），可继续转最终定价或导出 CSV";
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ConvertToPriceAsync()
    {
        if (IsBusy || !CanConvertToPrice) return;
        ErrorMessage = string.Empty;

        var defaultPrice = EffectiveFinalPrice > 0m ? EffectiveFinalPrice : ComputedFinalPrice;
        var defaultPriceText = defaultPrice.ToString("0.####", CultureInfo.InvariantCulture);
        var priceStr = _dialogs.PromptText(
            "转最终定价（生效为客户参考单价）",
            $"请输入「{QuoteNo}」的最终确认单价（元，> 0）：\r\n生效后将写入客户物料历史参考价，报价单随即锁定不可修改。",
            placeholder: defaultPriceText,
            confirmButtonText: "确认定价",
            required: true,
            requiredMessage: "请输入大于 0 的最终单价",
            maxLength: 32,
            initialValue: defaultPriceText);
        if (priceStr is null) return;

        if (!MoneyPrecision.TryParseStrictDecimal(priceStr, out var finalPrice) || finalPrice <= 0m)
        {
            ErrorMessage = "最终确认单价必须为大于 0 的有效数字（禁止逗号等字符）";
            return;
        }

        IsBusy = true;
        try
        {
            var req = new MaterialQuotePriceRequest
            {
                Id = QuoteId,
                FinalPrice = MaterialQuoteCalculator.RoundMoney(finalPrice),
                EffectiveAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
            };
            var priced = await _apiClient.PriceMaterialQuoteAsync(req);
            ApplyQuote(priced);
            HasChanges = true;
            StatusMessage = $"已完成最终定价：¥ {MaterialQuoteCalculator.FormatPrice3(priced.FinalPrice)}，已同步至客户参考单价";
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ExportQuoteAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        IsBusy = true;
        try
        {
            if (string.IsNullOrWhiteSpace(QuoteId) || (_isDirty && IsEditable))
            {
                var saved = await SaveDraftCoreAsync();
                if (saved is null) return;
            }

            var download = await _apiClient.ExportMaterialQuoteAsync(QuoteId);
            var defaultName = !string.IsNullOrWhiteSpace(download.FileName)
                ? download.FileName
                : $"{(string.IsNullOrWhiteSpace(QuoteNo) ? "material-quote" : QuoteNo)}.csv";
            var savePath = _dialogs.PickSaveFile("导出报价单 CSV", defaultName, "CSV 文件 (*.csv)|*.csv|所有文件 (*.*)|*.*");
            if (string.IsNullOrWhiteSpace(savePath)) return;

            await File.WriteAllBytesAsync(savePath, download.Bytes);
            StatusMessage = $"报价单 CSV 已导出至：{savePath}";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"导出报价单失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task VoidQuoteAsync()
    {
        if (IsBusy || !CanVoid) return;
        if (!_dialogs.Confirm("作废报价单", $"确定要作废报价单「{QuoteNo}」吗？\r\n作废后该单据将不可编辑，并同步重算来源首次交付的报价状态。", warning: true))
        {
            return;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            await _apiClient.VoidMaterialQuoteAsync(QuoteId);
            Status = MaterialQuoteStatuses.Void;
            HasChanges = true;
            StatusMessage = $"报价单 {QuoteNo} 已作废";
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(HasChanges);

    private static decimal ParseNonNegative(string? text)
        => MoneyPrecision.TryParseStrictDecimal(text, out var v) && v > 0m
            ? v
            : 0m;

    private static bool TryParseNonNegativeInput(string? text, out decimal value)
    {
        var trimmed = (text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            value = 0m;
            return true;
        }
        return MoneyPrecision.TryParseStrictDecimal(trimmed, out value);
    }

    private static bool TryParseOptionalDateUnix(string? text, bool endOfDay, out long unixSeconds, out string error)
    {
        unixSeconds = 0;
        error = string.Empty;
        var trimmed = (text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return true;

        if (!BeijingTime.TryParseDate(trimmed, out var date))
        {
            error = "请按 YYYY-MM-DD 格式填写";
            return false;
        }
        var dto = endOfDay
            ? new DateTimeOffset(date.Year, date.Month, date.Day, 23, 59, 59, TimeSpan.FromHours(8))
            : new DateTimeOffset(date.Year, date.Month, date.Day, 0, 0, 0, TimeSpan.FromHours(8));
        unixSeconds = dto.ToUnixTimeSeconds();
        return true;
    }
}
