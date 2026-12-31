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
    public string LineAmountText => $"¥{OutboundDomainHelper.FormatMoney3(LineAmount)}";

    public CorrectLineVm(string materialId, string name, string model, string unit, decimal? quantity, decimal price, bool taxIncluded, Action onChanged)
    {
        MaterialId = materialId;
        Name = name;
        Model = model;
        Unit = unit;
        _onChanged = onChanged;

        _syncing = true;
        _quantity = quantity;
        _quantityText = quantity.HasValue ? OutboundDomainHelper.FormatQty(quantity.Value) : string.Empty;
        _price = price;
        _priceText = price > 0m ? price.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
        _taxIncluded = taxIncluded;
        _syncing = false;
    }

    partial void OnQuantityTextChanged(string value)
    {
        if (_syncing) return;
        _syncing = true;
        var t = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(t)) { HasInvalidQuantity = false; Quantity = null; }
        else if (MoneyPrecision.TryParseStrictDecimal(t, out var p) && p > 0m) { HasInvalidQuantity = false; Quantity = p; }
        else { HasInvalidQuantity = true; Quantity = null; }
        _syncing = false;
        OnPropertyChanged(nameof(LineAmount));
        OnPropertyChanged(nameof(LineAmountText));
        _onChanged();
    }

    partial void OnPriceTextChanged(string value)
    {
        if (_syncing) return;
        _syncing = true;
        var t = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(t)) { HasInvalidPrice = false; Price = 0m; }
        else if (MoneyPrecision.TryParseStrictDecimal(t, out var p) && p >= 0m) { HasInvalidPrice = false; Price = p; }
        else { HasInvalidPrice = true; }
        _syncing = false;
        OnPropertyChanged(nameof(LineAmount));
        OnPropertyChanged(nameof(LineAmountText));
        _onChanged();
    }

    partial void OnTaxIncludedChanged(bool value) => _onChanged();
}

public sealed partial class OutboundCorrectViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly bool _canEditCustomer;
    private bool _initializing;

    public OutboundOrderItem Order { get; }
    public IReadOnlyList<string> OrderTypeOptions { get; } = OutboundTypes.All;
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<CorrectLineVm> Lines { get; } = [];

    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _selectedType;
    [ObservableProperty] private string _headerTaxMode;
    [ObservableProperty] private string _remark;
    [ObservableProperty] private string _reason = string.Empty;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"原单号修正 · {Order.Code}";
    public bool IsReceivableType => OutboundDomainHelper.IsReceivableType(SelectedType);
    public bool CustomerChanged => SelectedCustomer is not null && !string.Equals(SelectedCustomer.Id, Order.CustomerId, StringComparison.Ordinal);
    public string SelectedCustomerTaxMode => TaxModes.NormalizePartnerDefault(SelectedCustomer?.DefaultTaxMode);
    public bool NeedsExplicitTaxConfirm => CustomerChanged && IsReceivableType && TaxModes.PartnerRequiresExplicitConfirm(SelectedCustomerTaxMode);
    public bool IsHeaderTaxIncluded => string.Equals(HeaderTaxMode, TaxModes.Included, StringComparison.Ordinal);
    public bool IsHeaderTaxExcluded => string.Equals(HeaderTaxMode, TaxModes.Excluded, StringComparison.Ordinal);
    public bool IsBusy => IsLoading || IsSaving;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public decimal TotalAmount => Lines.Sum(l => l.LineAmount);
    public decimal TaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalAmount)}";
    public string TaxableAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TaxableAmount)}";

    public event Action<bool>? RequestClose;

    public OutboundCorrectViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, OutboundOrderItem order, bool canEditCustomer)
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
            SelectedCustomer = Customers.FirstOrDefault(c => c.Id == Order.CustomerId)
                               ?? new CustomerItem { Id = Order.CustomerId, Name = Order.CustomerName };
            if (!Customers.Contains(SelectedCustomer)) Customers.Insert(0, SelectedCustomer);

            OperatingEntities.Clear();
            OperatingEntities.Add(new OperatingEntityOption { Id = string.Empty, Name = "默认经营主体", ShortName = "默认经营主体" });
            foreach (var e in await entTask) OperatingEntities.Add(e);
            SelectedOperatingEntity = !string.IsNullOrWhiteSpace(Order.OperatingEntityId)
                ? OperatingEntities.FirstOrDefault(x => x.Id == Order.OperatingEntityId) ?? OperatingEntities[0]
                : OperatingEntities[0];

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
            ErrorMessage = $"加载原单数据失败：{ApiErrorFormatter.Format(ex)}";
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
            var ent = OperatingEntities.FirstOrDefault(x => x.Id == value.OperatingEntityId);
            if (ent is not null) SelectedOperatingEntity = ent;
        }
        if (CustomerChanged)
        {
            var norm = TaxModes.NormalizePartnerDefault(value.DefaultTaxMode);
            HeaderTaxMode = norm is TaxModes.Included or TaxModes.Excluded ? norm : (IsReceivableType ? string.Empty : TaxModes.Included);
        }
    }

    partial void OnHeaderTaxModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsHeaderTaxIncluded));
        OnPropertyChanged(nameof(IsHeaderTaxExcluded));
        if (!_initializing && TaxModes.IsExplicitDocumentMode(value))
        {
            var inc = value == TaxModes.Included;
            foreach (var l in Lines) l.TaxIncluded = inc;
        }
        RecalculateTotals();
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnIsSavingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));

    private void RecalculateTotals()
    {
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(TaxableAmountText));
    }

    [RelayCommand]
    private void SelectTaxMode(string? mode)
    {
        if (TaxModes.IsExplicitDocumentMode(mode)) HeaderTaxMode = mode!;
    }

    [RelayCommand]
    private async Task AddMaterialsAsync()
    {
        var existing = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        var picked = await _dialogs.PickMaterialsAsync(existing);
        if (picked is null || picked.Count == 0) return;

        foreach (var m in picked)
        {
            if (existing.Contains(m.Id)) continue;
            Lines.Add(new CorrectLineVm(m.Id, m.Name, m.Model, m.Unit, quantity: null, price: 0m, taxIncluded: !IsHeaderTaxExcluded, onChanged: RecalculateTotals));
        }
        RecalculateTotals();
    }

    [RelayCommand]
    private void RemoveLine(CorrectLineVm? line)
    {
        if (line is not null) { Lines.Remove(line); RecalculateTotals(); }
    }

    [RelayCommand]
    public async Task SubmitAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;

        if (SelectedCustomer is null || string.IsNullOrWhiteSpace(SelectedCustomer.Id)) { ErrorMessage = "请选择客户。"; return; }
        if (string.IsNullOrWhiteSpace(Reason)) { ErrorMessage = "请填写修正原因（将写入审计日志）。"; return; }
        if (Lines.Count == 0) { ErrorMessage = "物料明细不能为空。"; return; }

        foreach (var l in Lines)
        {
            if (l.HasInvalidQuantity || l.Quantity is not > 0m) { ErrorMessage = $"请填写物料「{l.Name}」的大于 0 的数量。"; return; }
            if (l.HasInvalidPrice || l.Price < 0m) { ErrorMessage = $"物料「{l.Name}」单价格式无效。"; return; }
        }

        var effectiveTax = TaxModes.IsExplicitDocumentMode(HeaderTaxMode)
            ? HeaderTaxMode
            : (!IsReceivableType ? TaxModes.Included : string.Empty);
        if (string.IsNullOrEmpty(effectiveTax)) { ErrorMessage = "请先明确选择本单「含税」或「未税」。"; return; }

        string? savePartnerDefault = null;
        if (NeedsExplicitTaxConfirm)
        {
            var inc = Lines.Where(l => l.TaxIncluded).ToList();
            var exc = Lines.Where(l => !l.TaxIncluded).ToList();
            var taxRes = await _dialogs.ShowTaxConfirmAsync(new LinuxTaxConfirmRequest(
                PartnerKindLabel: "客户",
                PartnerName: SelectedCustomer.Name,
                PartnerDefaultTaxMode: SelectedCustomerTaxMode,
                HeaderTaxMode: effectiveTax,
                IncludedLineCount: inc.Count,
                ExcludedLineCount: exc.Count,
                IncludedAmount: inc.Sum(l => l.LineAmount),
                ExcludedAmount: exc.Sum(l => l.LineAmount),
                CanSavePartnerDefault: _canEditCustomer,
                ConfirmButtonText: "确认修正"));
            if (!taxRes.Confirmed) return;
            savePartnerDefault = taxRes.SavePartnerDefaultMode;
        }

        IsSaving = true;
        try
        {
            await _apiClient.CorrectOutboundAsync(new OutboundOrderCorrectRequest
            {
                Code = Order.Code,
                RevisionNo = Order.RevisionNo,
                CustomerId = SelectedCustomer.Id,
                OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                Type = SelectedType,
                TaxMode = effectiveTax,
                Remark = Remark?.Trim() ?? string.Empty,
                Reason = Reason.Trim(),
                Materials = Lines.Select(l => new OutboundCorrectMaterial
                {
                    MaterialId = l.MaterialId,
                    Quantity = l.Quantity!.Value,
                    Price = l.Price,
                    TaxMode = l.TaxIncluded ? TaxModes.Included : TaxModes.Excluded
                }).ToList()
            });

            if (!string.IsNullOrWhiteSpace(savePartnerDefault))
            {
                try { await _apiClient.SetCustomerDefaultTaxModeAsync(SelectedCustomer.Id, savePartnerDefault); } catch { }
            }
            RequestClose?.Invoke(true);
        }
        catch (ApiTransportException ex)
        {
            ErrorMessage = $"{ex.Message} 请先刷新出库列表核对修正结果，切勿重复提交。";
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

    [RelayCommand]
    private void Cancel()
    {
        if (!IsBusy) RequestClose?.Invoke(false);
    }
}
