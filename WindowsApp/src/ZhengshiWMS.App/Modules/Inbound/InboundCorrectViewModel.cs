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

namespace ZhengshiWMS.App.Modules.Inbound;

public sealed partial class InboundCorrectLineVm : ObservableObject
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

    public InboundCorrectLineVm(
        string materialId, string name, string model, string unit,
        decimal? quantity, decimal price, bool taxIncluded, Action onChanged)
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

    partial void OnQuantityChanged(decimal? value)
    {
        if (!_syncing)
        {
            _syncing = true;
            HasInvalidQuantity = false;
            QuantityText = value.HasValue ? OutboundDomainHelper.FormatQty(value.Value) : string.Empty;
            _syncing = false;
        }
        Notify();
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
        Notify();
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
        Notify();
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
        Notify();
    }

    partial void OnTaxIncludedChanged(bool value) => Notify();

    private void Notify()
    {
        OnPropertyChanged(nameof(LineAmount));
        OnPropertyChanged(nameof(SubtotalText));
        _onChanged();
    }
}

/// <summary>
/// 已核验入库单原单修正 ViewModel（1:1 对齐 web/src/views/inbound/receipt/components/Correct.vue）。
/// </summary>
public sealed partial class InboundCorrectViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly bool _canEditSupplier;
    private readonly bool _canEditCustomer;

    public InboundReceiptItem Receipt { get; }
    public IReadOnlyList<string> TypeOptions { get; } = InboundTypes.Creatable;
    public ObservableCollection<SupplierItem> Suppliers { get; } = [];
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<CarrierItem> Carriers { get; } = [];
    public ObservableCollection<InboundCorrectLineVm> Lines { get; } = [];

    [ObservableProperty] private string _selectedType;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private DateTime? _receivingDate;
    [ObservableProperty] private string _headerTaxMode = TaxModes.Included;
    [ObservableProperty] private CarrierItem? _selectedCarrier;
    [ObservableProperty] private string _carrierCostText;
    [ObservableProperty] private string _otherCostText;
    [ObservableProperty] private string _reason = string.Empty;
    [ObservableProperty] private string _remark;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    private bool _initializing;

    public string WindowTitle => $"原单修正 · {Receipt.Code}";
    public string BannerText => $"原单修正：{Receipt.Code}（保留原单号，记录审计日志）。支持修正往来单位、数量、物料、单价、计税和入库日期；如更换往来单位，将原子撤销旧伙伴下本单产生的流水并在新伙伴入账，手工付款/回款不受影响。";
    public bool IsReturn => InboundDomainHelper.IsReturnType(SelectedType);
    public bool IsSupplierMode => !IsReturn;
    public bool IsBusy => IsLoading || IsSaving;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public decimal TotalAmount => Lines.Sum(l => l.LineAmount);
    public decimal TaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalAmount)}";
    public string TaxableAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TaxableAmount)}";
    public bool PartnerChanged
    {
        get
        {
            var wasReturn = InboundDomainHelper.IsReturnType(Receipt.Type);
            if (wasReturn != IsReturn) return true;
            return IsReturn
                ? !string.Equals(SelectedCustomer?.Id, Receipt.CustomerId, StringComparison.Ordinal)
                : !string.Equals(SelectedSupplier?.Id, Receipt.SupplierId, StringComparison.Ordinal);
        }
    }
    public string SelectedPartnerTaxMode => TaxModes.NormalizePartnerDefault(
        IsReturn ? (SelectedCustomer?.DefaultTaxMode ?? Receipt.PartnerDefaultTaxMode) : (SelectedSupplier?.DefaultTaxMode ?? Receipt.PartnerDefaultTaxMode));
    public bool NeedsExplicitTaxConfirm => PartnerChanged && TaxModes.PartnerRequiresExplicitConfirm(SelectedPartnerTaxMode);
    public bool ShowTaxUnselectedBanner => NeedsExplicitTaxConfirm && !TaxModes.IsExplicitDocumentMode(HeaderTaxMode);
    public string TaxUnselectedBannerText => string.Equals(SelectedPartnerTaxMode, TaxModes.Unset, StringComparison.Ordinal)
        ? $"新选{(IsReturn ? "退货客户" : "供应商")}尚未设置默认计税方式，请明确选择本单「含税」或「未税」（提交时可一键补全档案）。"
        : $"新选{(IsReturn ? "退货客户" : "供应商")}为「混合（按单确认）」，请明确选择本单「含税」或「未税」。";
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

    public InboundCorrectViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        InboundReceiptItem receipt,
        bool canEditSupplier = false,
        bool canEditCustomer = false)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _canEditSupplier = canEditSupplier;
        _canEditCustomer = canEditCustomer;
        Receipt = receipt;

        _selectedType = InboundTypes.Creatable.Contains(receipt.Type, StringComparer.Ordinal)
            ? receipt.Type
            : InboundTypes.Purchase;
        _receivingDate = receipt.ReceivingDate > 0 ? BeijingTime.FromUnix(receipt.ReceivingDate).Date : BeijingTime.Today;
        _headerTaxMode = string.Equals(receipt.TaxMode, TaxModes.Excluded, StringComparison.Ordinal) ? TaxModes.Excluded : TaxModes.Included;
        _carrierCostText = receipt.CarrierCost.ToString("0.###", CultureInfo.InvariantCulture);
        _otherCostText = receipt.OtherCost.ToString("0.###", CultureInfo.InvariantCulture);
        _remark = receipt.Remark ?? string.Empty;

        foreach (var m in InboundDomainHelper.SortedMaterials(receipt))
        {
            var qty = m.EffectiveQuantity;
            Lines.Add(new InboundCorrectLineVm(
                m.Id, m.Name, m.Model, m.Unit,
                qty > 0m ? qty : null,
                m.Price,
                !string.Equals(m.TaxMode, TaxModes.Excluded, StringComparison.Ordinal),
                Recalculate));
        }
    }

    public async Task InitializeAsync()
    {
        _initializing = true;
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            var supTask = _apiClient.GetSuppliersAsync();
            var cusTask = _apiClient.GetCustomersAsync();
            var entTask = _apiClient.GetOperatingEntityOptionsAsync("all");
            var carTask = _apiClient.GetCarriersAsync(1, 100);
            await Task.WhenAll(supTask, cusTask, entTask, carTask);

            Suppliers.Clear();
            foreach (var s in await supTask) Suppliers.Add(s);
            if (!string.IsNullOrWhiteSpace(Receipt.SupplierId))
            {
                SelectedSupplier = Suppliers.FirstOrDefault(s => string.Equals(s.Id, Receipt.SupplierId, StringComparison.Ordinal));
                if (SelectedSupplier is null && !string.IsNullOrWhiteSpace(Receipt.SupplierName))
                {
                    var fallback = new SupplierItem { Id = Receipt.SupplierId, Name = Receipt.SupplierName };
                    Suppliers.Insert(0, fallback);
                    SelectedSupplier = fallback;
                }
            }

            Customers.Clear();
            foreach (var c in await cusTask) Customers.Add(c);
            if (!string.IsNullOrWhiteSpace(Receipt.CustomerId))
            {
                SelectedCustomer = Customers.FirstOrDefault(c => string.Equals(c.Id, Receipt.CustomerId, StringComparison.Ordinal));
                if (SelectedCustomer is null && !string.IsNullOrWhiteSpace(Receipt.CustomerName))
                {
                    var fallback = new CustomerItem { Id = Receipt.CustomerId, Name = Receipt.CustomerName };
                    Customers.Insert(0, fallback);
                    SelectedCustomer = fallback;
                }
            }

            OperatingEntities.Clear();
            OperatingEntities.Add(new OperatingEntityOption { Id = string.Empty, Name = "不更改我方主体", ShortName = "不更改我方主体" });
            foreach (var e in await entTask) OperatingEntities.Add(e);
            if (!string.IsNullOrWhiteSpace(Receipt.OperatingEntityId))
            {
                var found = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, Receipt.OperatingEntityId, StringComparison.Ordinal));
                if (found is null)
                {
                    found = new OperatingEntityOption
                    {
                        Id = Receipt.OperatingEntityId,
                        Name = string.IsNullOrWhiteSpace(Receipt.OperatingEntityName) ? Receipt.OperatingEntityShortName : Receipt.OperatingEntityName,
                        ShortName = Receipt.OperatingEntityShortName
                    };
                    OperatingEntities.Add(found);
                }
                SelectedOperatingEntity = found;
            }
            else
            {
                SelectedOperatingEntity = OperatingEntities[0];
            }

            Carriers.Clear();
            Carriers.Add(new CarrierItem { Id = string.Empty, Name = "无承运商" });
            foreach (var c in (await carTask).List) Carriers.Add(c);
            if (!string.IsNullOrWhiteSpace(Receipt.CarrierId))
            {
                var found = Carriers.FirstOrDefault(c => string.Equals(c.Id, Receipt.CarrierId, StringComparison.Ordinal));
                if (found is null && !string.IsNullOrWhiteSpace(Receipt.CarrierName))
                {
                    found = new CarrierItem { Id = Receipt.CarrierId, Name = Receipt.CarrierName };
                    Carriers.Add(found);
                }
                SelectedCarrier = found ?? Carriers[0];
            }
            else
            {
                SelectedCarrier = Carriers[0];
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载基础资料失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            _initializing = false;
            IsLoading = false;
        }
    }

    partial void OnSelectedTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsReturn));
        OnPropertyChanged(nameof(IsSupplierMode));
        if (!_initializing)
        {
            if (IsReturn) SelectedSupplier = null;
            else SelectedCustomer = null;
        }
    }

    partial void OnSelectedSupplierChanged(SupplierItem? value)
    {
        if (!_initializing && value is not null)
        {
            if (!string.IsNullOrWhiteSpace(value.OperatingEntityId))
            {
                SyncOperatingEntity(value.OperatingEntityId);
            }
            if (PartnerChanged)
            {
                var norm = TaxModes.NormalizePartnerDefault(value.DefaultTaxMode);
                HeaderTaxMode = norm is TaxModes.Included or TaxModes.Excluded ? norm : string.Empty;
            }
            NotifyPartnerTaxChanged();
        }
    }

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        if (!_initializing && value is not null)
        {
            if (!string.IsNullOrWhiteSpace(value.OperatingEntityId))
            {
                SyncOperatingEntity(value.OperatingEntityId);
            }
            if (PartnerChanged)
            {
                var norm = TaxModes.NormalizePartnerDefault(value.DefaultTaxMode);
                HeaderTaxMode = norm is TaxModes.Included or TaxModes.Excluded ? norm : string.Empty;
            }
            NotifyPartnerTaxChanged();
        }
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
            foreach (var line in Lines) line.TaxIncluded = included;
        }
        Recalculate();
    }

    private void NotifyPartnerTaxChanged()
    {
        OnPropertyChanged(nameof(PartnerChanged));
        OnPropertyChanged(nameof(SelectedPartnerTaxMode));
        OnPropertyChanged(nameof(NeedsExplicitTaxConfirm));
        OnPropertyChanged(nameof(ShowTaxUnselectedBanner));
        OnPropertyChanged(nameof(TaxUnselectedBannerText));
    }

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnIsSavingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void SyncOperatingEntity(string entityId)
    {
        var match = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, entityId, StringComparison.Ordinal));
        if (match is not null)
        {
            SelectedOperatingEntity = match;
        }
    }

    private void Recalculate()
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
            Lines.Add(new InboundCorrectLineVm(m.Id, m.Name, m.Model, m.Unit, null, 0m, HeaderTaxIncluded, Recalculate));
        }
        Recalculate();
    }

    [RelayCommand]
    private void RemoveLine(InboundCorrectLineVm? line)
    {
        if (line is null) return;
        Lines.Remove(line);
        Recalculate();
    }

    [RelayCommand]
    public async Task SubmitAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;

        if (IsReturn)
        {
            if (SelectedCustomer is null || string.IsNullOrWhiteSpace(SelectedCustomer.Id))
            {
                ErrorMessage = "请选择退货客户。";
                return;
            }
        }
        else
        {
            if (SelectedSupplier is null || string.IsNullOrWhiteSpace(SelectedSupplier.Id))
            {
                ErrorMessage = "请选择供应商。";
                return;
            }
        }

        if (string.IsNullOrWhiteSpace(Reason))
        {
            ErrorMessage = "请填写修正原因（用于审计记录）。";
            return;
        }
        if (Lines.Count == 0)
        {
            ErrorMessage = "物料明细不能为空。";
            return;
        }

        for (var i = 0; i < Lines.Count; i++)
        {
            var l = Lines[i];
            if (l.HasInvalidQuantity)
            {
                ErrorMessage = $"第 {i + 1} 行「{l.Name}」的数量格式无效（仅支持非负数字）。";
                return;
            }
            if (l.Quantity is null || l.Quantity <= 0m)
            {
                ErrorMessage = l.Quantity is null
                    ? $"请填写第 {i + 1} 行「{l.Name}」的数量。"
                    : $"第 {i + 1} 行「{l.Name}」数量必须大于 0。";
                return;
            }
            if (l.HasInvalidPrice)
            {
                ErrorMessage = $"第 {i + 1} 行「{l.Name}」的单价格式无效（仅支持非负数字）。";
                return;
            }
            if (l.Price < 0m)
            {
                ErrorMessage = $"第 {i + 1} 行「{l.Name}」单价不能小于 0。";
                return;
            }
        }

        if (!TryParseNonNegative(CarrierCostText, out var carrierCost))
        {
            ErrorMessage = "运费必须为大于或等于 0 的数字。";
            return;
        }
        if (!TryParseNonNegative(OtherCostText, out var otherCost))
        {
            ErrorMessage = "其他费用必须为大于或等于 0 的数字。";
            return;
        }

        if (!TaxModes.IsExplicitDocumentMode(HeaderTaxMode))
        {
            ErrorMessage = $"新选{(IsReturn ? "退货客户" : "供应商")}尚未设置明确默认计税方式（或为混合计税），请先选择本单「含税」或「未税」。";
            return;
        }

        string? savePartnerDefaultMode = null;
        if (NeedsExplicitTaxConfirm)
        {
            var includedLines = Lines.Where(l => l.TaxIncluded).ToList();
            var excludedLines = Lines.Where(l => !l.TaxIncluded).ToList();
            var partnerName = IsReturn ? SelectedCustomer!.Name : SelectedSupplier!.Name;
            var taxConfirm = _dialogs.ShowTaxConfirmDialog(new TaxConfirmRequest(
                PartnerKindLabel: IsReturn ? "客户" : "供应商",
                PartnerName: partnerName,
                PartnerDefaultTaxMode: SelectedPartnerTaxMode,
                HeaderTaxMode: HeaderTaxMode,
                IncludedLineCount: includedLines.Count,
                ExcludedLineCount: excludedLines.Count,
                IncludedAmount: includedLines.Sum(l => l.LineAmount),
                ExcludedAmount: excludedLines.Sum(l => l.LineAmount),
                CanSavePartnerDefault: IsReturn ? _canEditCustomer : _canEditSupplier,
                ConfirmButtonText: "确认原单修正"));
            if (!taxConfirm.Confirmed) return;
            savePartnerDefaultMode = taxConfirm.SavePartnerDefaultMode;
        }

        IsSaving = true;
        try
        {
            await _apiClient.CorrectInboundReceiptAsync(new InboundReceiptCorrectRequest
            {
                Id = Receipt.Id,
                RevisionNo = Receipt.RevisionNo,
                Type = SelectedType,
                SupplierId = IsReturn ? null : SelectedSupplier!.Id,
                CustomerId = IsReturn ? SelectedCustomer!.Id : null,
                OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                ReceivingDate = ReceivingDate.HasValue ? BeijingTime.FormatDate(ReceivingDate.Value) : null,
                TaxMode = HeaderTaxMode,
                CarrierId = string.IsNullOrWhiteSpace(SelectedCarrier?.Id) ? null : SelectedCarrier.Id,
                CarrierCost = carrierCost,
                OtherCost = otherCost,
                Remark = Remark?.Trim() ?? string.Empty,
                Reason = Reason.Trim(),
                Materials = Lines.Select(l => new InboundPricedMaterial
                {
                    MaterialId = l.MaterialId,
                    Quantity = l.Quantity!.Value,
                    Price = l.Price,
                    TaxMode = l.TaxIncluded ? TaxModes.Included : TaxModes.Excluded
                }).ToList()
            });
            if (!string.IsNullOrWhiteSpace(savePartnerDefaultMode))
            {
                await PartnerTaxHelper.TrySavePartnerDefaultTaxModeAsync(
                    _apiClient,
                    _dialogs,
                    isCustomer: IsReturn,
                    IsReturn ? SelectedCustomer!.Id : SelectedSupplier!.Id,
                    IsReturn ? SelectedCustomer!.Name : SelectedSupplier!.Name,
                    savePartnerDefaultMode);
            }
            SavedSucceeded?.Invoke();
        }
        catch (ApiTransportException ex)
        {
            ErrorMessage = $"{ex.Message} 请先刷新入库列表核对修正结果，切勿盲目重复提交。";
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

    private static bool TryParseNonNegative(string? text, out decimal value)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            value = 0m;
            return true;
        }
        return MoneyPrecision.TryParseStrictDecimal(trimmed, out value);
    }
}
