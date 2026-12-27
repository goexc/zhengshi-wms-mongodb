using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Outbound;

public sealed partial class CorrectLineVm : ObservableObject
{
    private readonly Action _onChanged;
    private bool _syncing;

    public string MaterialId { get; }
    public string Name { get; }
    public string Model { get; }
    public string Unit { get; }

    [ObservableProperty] private decimal? _quantity;
    [ObservableProperty] private string _quantityText = string.Empty;
    [ObservableProperty] private decimal _price;
    [ObservableProperty] private string _priceText = string.Empty;
    [ObservableProperty] private bool _taxIncluded = true;

    public bool HasInvalidQuantity { get; private set; }
    public bool HasInvalidPrice { get; private set; }
    public decimal LineAmount => (Quantity ?? 0m) * Price;
    public string SubtotalText => $"¥{OutboundDomainHelper.FormatMoney3(LineAmount)}";

    public CorrectLineVm(string materialId, string name, string model, string unit, decimal? quantity, decimal price, bool taxIncluded, Action onChanged)
    {
        _onChanged = onChanged;
        MaterialId = materialId;
        Name = name;
        Model = model;
        Unit = unit;

        _syncing = true;
        _quantity = quantity;
        _quantityText = quantity.HasValue ? OutboundDomainHelper.FormatQty(quantity.Value) : string.Empty;
        _price = price;
        _priceText = price > 0m ? price.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
        _taxIncluded = taxIncluded;
        _syncing = false;
    }

    partial void OnQuantityChanged(decimal? value)
    {
        if (!_syncing)
        {
            _syncing = true;
            HasInvalidQuantity = false;
            QuantityText = value.HasValue ? OutboundDomainHelper.FormatQty(value.Value) : string.Empty;
            _syncing = false;
        }
        NotifySubtotal();
    }

    partial void OnQuantityTextChanged(string value)
    {
        if (_syncing) return;
        _syncing = true;
        var trimmed = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            HasInvalidQuantity = false;
            Quantity = null;
        }
        else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed))
        {
            HasInvalidQuantity = false;
            Quantity = parsed;
        }
        else
        {
            HasInvalidQuantity = true;
            Quantity = null;
        }
        _syncing = false;
        NotifySubtotal();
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
        NotifySubtotal();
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
        NotifySubtotal();
    }

    partial void OnTaxIncludedChanged(bool value) => _onChanged();

    private void NotifySubtotal()
    {
        OnPropertyChanged(nameof(LineAmount));
        OnPropertyChanged(nameof(SubtotalText));
        _onChanged();
    }
}

/// <summary>
/// 出库单原单号修正 ViewModel（1:1 对齐 web/src/views/outbound/receipt/components/Correct.vue）。
/// 保留原单号，不触碰库存，同步应收流水、开票池、首次交付并记录审计日志。
/// </summary>
public sealed partial class OutboundCorrectViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly bool _canEditCustomer;
    private bool _initializing;

    public OutboundOrderItem Order { get; }
    public IReadOnlyList<string> OrderTypeOptions { get; } = OutboundTypes.All;
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<CorrectLineVm> Lines { get; } = [];

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _selectedType;
    [ObservableProperty] private string _headerTaxMode = TaxModes.Included;
    [ObservableProperty] private string _reason = string.Empty;
    [ObservableProperty] private string _remark;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"原单修正 · {Order.Code}";
    public string BannerText => $"原单号 {Order.Code} 保持不变；不触碰库存，自动同步应收流水、开票池、首次交付并记录审计日志。";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsBusy => IsLoading || IsSaving;
    public decimal TotalAmount => Lines.Sum(l => l.LineAmount);
    public decimal TaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalAmount)}";
    public string TaxableAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TaxableAmount)}";
    public bool IsReceivableType => OutboundDomainHelper.IsReceivableType(SelectedType);
    public bool CustomerChanged => SelectedCustomer is not null && !string.Equals(SelectedCustomer.Id, Order.CustomerId, StringComparison.Ordinal);
    public string SelectedCustomerTaxMode => TaxModes.NormalizePartnerDefault(SelectedCustomer?.DefaultTaxMode ?? Order.PartnerDefaultTaxMode);
    public bool NeedsExplicitTaxConfirm => IsReceivableType && CustomerChanged && TaxModes.PartnerRequiresExplicitConfirm(SelectedCustomerTaxMode);
    public bool ShowTaxUnselectedBanner => NeedsExplicitTaxConfirm && !TaxModes.IsExplicitDocumentMode(HeaderTaxMode);
    public string TaxUnselectedBannerText => string.Equals(SelectedCustomerTaxMode, TaxModes.Unset, StringComparison.Ordinal)
        ? "新选客户尚未设置默认计税方式，请明确选择本单「含税」或「未税」（提交时可一键补全档案）。"
        : "新选客户为「混合（按单确认）」，请明确选择本单「含税」或「未税」。";
    public bool IsHeaderTaxIncluded
    {
        get => string.Equals(HeaderTaxMode, TaxModes.Included, StringComparison.Ordinal);
        set { if (value) HeaderTaxMode = TaxModes.Included; }
    }
    public bool IsHeaderTaxExcluded
    {
        get => string.Equals(HeaderTaxMode, TaxModes.Excluded, StringComparison.Ordinal);
        set { if (value) HeaderTaxMode = TaxModes.Excluded; }
    }
    public bool HeaderTaxIncluded
    {
        get => IsHeaderTaxIncluded;
        set => HeaderTaxMode = value ? TaxModes.Included : TaxModes.Excluded;
    }

    public event Action? SavedSucceeded;

    public OutboundCorrectViewModel(IWmsApiClient apiClient, IDialogService dialogs, OutboundOrderItem order, bool canEditCustomer = false)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _canEditCustomer = canEditCustomer;
        Order = order;
        _selectedType = string.IsNullOrWhiteSpace(order.Type) ? OutboundTypes.Sale : order.Type;
        _headerTaxMode = string.Equals(order.TaxMode, TaxModes.Excluded, StringComparison.Ordinal) ? TaxModes.Excluded : TaxModes.Included;
        _remark = order.Remark ?? string.Empty;
    }

    public async Task InitializeAsync()
    {
        _initializing = true;
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            var cusTask = _apiClient.GetCustomersAsync();
            var entTask = _apiClient.GetOperatingEntityOptionsAsync("all");
            var matTask = _apiClient.GetOutboundMaterialsAsync(Order.Code);
            await Task.WhenAll(cusTask, entTask, matTask);

            Customers.Clear();
            foreach (var c in await cusTask) Customers.Add(c);
            SelectedCustomer = Customers.FirstOrDefault(c => string.Equals(c.Id, Order.CustomerId, StringComparison.Ordinal));
            if (SelectedCustomer is null && !string.IsNullOrWhiteSpace(Order.CustomerId))
            {
                var fallback = new CustomerItem { Id = Order.CustomerId, Name = Order.CustomerName };
                Customers.Insert(0, fallback);
                SelectedCustomer = fallback;
            }

            OperatingEntities.Clear();
            OperatingEntities.Add(new OperatingEntityOption { Id = string.Empty, Name = "默认经营主体", ShortName = "默认经营主体" });
            foreach (var e in await entTask) OperatingEntities.Add(e);
            if (!string.IsNullOrWhiteSpace(Order.OperatingEntityId))
            {
                var found = OperatingEntities.FirstOrDefault(x => string.Equals(x.Id, Order.OperatingEntityId, StringComparison.Ordinal));
                if (found is null)
                {
                    found = new OperatingEntityOption
                    {
                        Id = Order.OperatingEntityId,
                        Name = string.IsNullOrWhiteSpace(Order.OperatingEntityName) ? Order.OperatingEntityShortName : Order.OperatingEntityName,
                        ShortName = Order.OperatingEntityShortName
                    };
                    OperatingEntities.Add(found);
                }
                SelectedOperatingEntity = found;
            }
            else
            {
                SelectedOperatingEntity = OperatingEntities[0];
            }

            Lines.Clear();
            foreach (var m in await matTask)
            {
                var lineTax = !string.Equals(m.TaxMode, TaxModes.Excluded, StringComparison.Ordinal);
                Lines.Add(new CorrectLineVm(m.MaterialId, m.Name, m.Model, m.Unit, m.Quantity, m.Price, lineTax, RecalculateTotals));
            }
            RecalculateTotals();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载单据数据失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            _initializing = false;
            IsLoading = false;
        }
    }

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        if (_initializing || value is null) return;
        if (!string.IsNullOrWhiteSpace(value.OperatingEntityId))
        {
            var matched = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, value.OperatingEntityId, StringComparison.Ordinal));
            if (matched is not null)
            {
                SelectedOperatingEntity = matched;
            }
        }
        if (!string.Equals(value.Id, Order.CustomerId, StringComparison.Ordinal))
        {
            var norm = TaxModes.NormalizePartnerDefault(value.DefaultTaxMode);
            HeaderTaxMode = norm is TaxModes.Included or TaxModes.Excluded ? norm : (IsReceivableType ? string.Empty : TaxModes.Included);
        }
        OnPropertyChanged(nameof(CustomerChanged));
        OnPropertyChanged(nameof(SelectedCustomerTaxMode));
        OnPropertyChanged(nameof(NeedsExplicitTaxConfirm));
        OnPropertyChanged(nameof(ShowTaxUnselectedBanner));
        OnPropertyChanged(nameof(TaxUnselectedBannerText));
    }

    partial void OnHeaderTaxModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsHeaderTaxIncluded));
        OnPropertyChanged(nameof(IsHeaderTaxExcluded));
        OnPropertyChanged(nameof(HeaderTaxIncluded));
        OnPropertyChanged(nameof(ShowTaxUnselectedBanner));
        if (_initializing) return;
        if (TaxModes.IsExplicitDocumentMode(value))
        {
            var included = string.Equals(value, TaxModes.Included, StringComparison.Ordinal);
            foreach (var l in Lines) l.TaxIncluded = included;
        }
        RecalculateTotals();
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnIsSavingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));

    private void RecalculateTotals()
    {
        OnPropertyChanged(nameof(TotalAmount));
        OnPropertyChanged(nameof(TaxableAmount));
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(TaxableAmountText));
    }

    [RelayCommand]
    private void AddMaterials()
    {
        var existing = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        var picked = _dialogs.PickMaterials(existing);
        if (picked is null || picked.Count == 0) return;

        foreach (var m in picked)
        {
            if (existing.Contains(m.Id)) continue;
            Lines.Add(new CorrectLineVm(m.Id, m.Name, m.Model, m.Unit, quantity: null, price: 0m, taxIncluded: HeaderTaxIncluded, onChanged: RecalculateTotals));
        }
        RecalculateTotals();
    }

    [RelayCommand]
    private void RemoveLine(CorrectLineVm? line)
    {
        if (line is null) return;
        Lines.Remove(line);
        RecalculateTotals();
    }

    [RelayCommand]
    public async Task SubmitAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;

        if (SelectedCustomer is null || string.IsNullOrWhiteSpace(SelectedCustomer.Id))
        {
            ErrorMessage = "请选择客户。";
            return;
        }
        if (string.IsNullOrWhiteSpace(Reason))
        {
            ErrorMessage = "请填写修正原因（将写入审计日志）。";
            return;
        }
        if (Lines.Count == 0)
        {
            ErrorMessage = "物料明细不能为空。";
            return;
        }
        foreach (var l in Lines)
        {
            if (l.HasInvalidQuantity)
            {
                ErrorMessage = $"物料「{l.Name}」的数量格式无效（仅支持非负数字，禁止逗号等字符）。";
                return;
            }
            if (l.Quantity is null || l.Quantity <= 0m)
            {
                ErrorMessage = l.Quantity is null
                    ? $"请填写物料「{l.Name}」的数量。"
                    : $"物料「{l.Name}」的数量必须大于 0。";
                return;
            }
            if (l.HasInvalidPrice)
            {
                ErrorMessage = $"物料「{l.Name}」的单价格式无效（仅支持非负数字，禁止逗号等字符）。";
                return;
            }
            if (l.Price < 0m)
            {
                ErrorMessage = $"物料「{l.Name}」的单价不能小于 0。";
                return;
            }
        }

        var effectiveHeaderTax = TaxModes.IsExplicitDocumentMode(HeaderTaxMode)
            ? HeaderTaxMode
            : (!IsReceivableType ? TaxModes.Included : string.Empty);
        if (string.IsNullOrEmpty(effectiveHeaderTax))
        {
            ErrorMessage = "新选客户尚未设置明确默认计税方式（或为混合计税），请先选择本单「含税」或「未税」。";
            return;
        }

        string? savePartnerDefaultMode = null;
        if (NeedsExplicitTaxConfirm)
        {
            var includedLines = Lines.Where(l => l.TaxIncluded).ToList();
            var excludedLines = Lines.Where(l => !l.TaxIncluded).ToList();
            var taxConfirm = _dialogs.ShowTaxConfirmDialog(new TaxConfirmRequest(
                PartnerKindLabel: "客户",
                PartnerName: SelectedCustomer.Name,
                PartnerDefaultTaxMode: SelectedCustomerTaxMode,
                HeaderTaxMode: effectiveHeaderTax,
                IncludedLineCount: includedLines.Count,
                ExcludedLineCount: excludedLines.Count,
                IncludedAmount: includedLines.Sum(l => l.LineAmount),
                ExcludedAmount: excludedLines.Sum(l => l.LineAmount),
                CanSavePartnerDefault: _canEditCustomer,
                ConfirmButtonText: "确认修正"));
            if (!taxConfirm.Confirmed) return;
            savePartnerDefaultMode = taxConfirm.SavePartnerDefaultMode;
        }

        IsSaving = true;
        try
        {
            var req = new OutboundOrderCorrectRequest
            {
                Code = Order.Code,
                RevisionNo = Order.RevisionNo,
                CustomerId = SelectedCustomer.Id,
                OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                Type = SelectedType,
                TaxMode = effectiveHeaderTax,
                Remark = Remark?.Trim() ?? string.Empty,
                Reason = Reason.Trim(),
                Materials = Lines.Select(l => new OutboundCorrectMaterial
                {
                    MaterialId = l.MaterialId,
                    Quantity = l.Quantity!.Value,
                    Price = l.Price,
                    TaxMode = l.TaxIncluded ? TaxModes.Included : TaxModes.Excluded
                }).ToList()
            };
            await _apiClient.CorrectOutboundAsync(req);
            if (!string.IsNullOrWhiteSpace(savePartnerDefaultMode))
            {
                await PartnerTaxHelper.TrySavePartnerDefaultTaxModeAsync(
                    _apiClient,
                    _dialogs,
                    isCustomer: true,
                    SelectedCustomer.Id,
                    SelectedCustomer.Name,
                    savePartnerDefaultMode);
            }
            SavedSucceeded?.Invoke();
        }
        catch (ApiTransportException ex)
        {
            ErrorMessage = $"{ex.Message} 请先刷新出库列表核对修正结果，切勿盲目重复提交。";
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsSaving = false;
        }
    }
}
