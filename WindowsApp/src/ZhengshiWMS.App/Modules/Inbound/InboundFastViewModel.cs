using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Modules.Outbound;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

public sealed partial class FastInboundLineVm : ObservableObject
{
    private readonly Action _onChanged;
    private bool _syncing;

    public string MaterialId { get; }
    public string Name { get; }
    public string Model { get; }
    public string Specification { get; }
    public string Unit { get; }
    public bool PriceAutoFetched { get; set; }

    [ObservableProperty] private decimal? _quantity;
    [ObservableProperty] private string _quantityText = string.Empty;
    [ObservableProperty] private decimal _price;
    [ObservableProperty] private string _priceText = string.Empty;
    [ObservableProperty] private bool _taxIncluded = true;

    public bool HasInvalidQuantity { get; private set; }
    public bool HasInvalidPrice { get; private set; }
    public string TitleDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SubDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";
    public decimal LineAmount => (Quantity ?? 0m) * Price;
    public string SubtotalText => $"¥{OutboundDomainHelper.FormatMoney3(LineAmount)}";
    public bool IsUnpriced => Price <= 0m;

    public FastInboundLineVm(
        string materialId, string name, string model, string specification, string unit,
        decimal? quantity, decimal price, bool taxIncluded, Action onChanged)
    {
        MaterialId = materialId;
        Name = name;
        Model = model;
        Specification = specification;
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

    public void ApplyReferencePrice(InboundLatestPriceItem info, bool allowTaxOverride = true)
    {
        PriceAutoFetched = true;
        if (info.Price > 0m && Price <= 0m)
        {
            _syncing = true;
            HasInvalidPrice = false;
            Price = info.Price;
            PriceText = info.Price.ToString("0.###", CultureInfo.InvariantCulture);
            if (allowTaxOverride && !string.IsNullOrWhiteSpace(info.TaxMode))
            {
                TaxIncluded = !string.Equals(info.TaxMode, TaxModes.Excluded, StringComparison.Ordinal);
            }
            _syncing = false;
            Notify();
        }
    }

    public void SetPrice(decimal newPrice)
    {
        _syncing = true;
        HasInvalidPrice = false;
        Price = newPrice;
        PriceText = newPrice.ToString("0.###", CultureInfo.InvariantCulture);
        _syncing = false;
        Notify();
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
        OnPropertyChanged(nameof(IsUnpriced));
        _onChanged();
    }
}

/// <summary>
/// 财务一步带价录单 ViewModel（直达已核验并入账，1:1 对齐 web/src/views/inbound/receipt/components/FastInbound.vue）。
/// 含参考单价按需带入、悬停选价与不确定网络错误锁定防重机制。
/// </summary>
public sealed partial class InboundFastViewModel : ObservableObject, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly bool _canEditSupplier;
    private readonly bool _canEditCustomer;
    private int _historySeq;
    private int _priceSeq;
    private bool _initializing;

    public IReadOnlyList<string> TypeOptions { get; } = InboundTypes.Creatable;
    public ObservableCollection<SupplierItem> Suppliers { get; } = [];
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<CarrierItem> Carriers { get; } = [];
    public ObservableCollection<InboundRecentSupplierItem> RecentSuppliers { get; } = [];
    public ObservableCollection<HistoryReceiptOption> HistoryReceipts { get; } = [];
    public ObservableCollection<InboundPartnerMaterialItem> PartnerMaterials { get; } = [];
    public OutboundMaterialSearchViewModel MaterialSearch { get; }
    public ObservableCollection<FastInboundLineVm> Lines { get; } = [];
    public ObservableCollection<AttachmentItemModel> Attachments { get; } = [];

    [ObservableProperty] private int _activeStep;
    [ObservableProperty] private string _selectedType = InboundTypes.Purchase;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private CarrierItem? _selectedCarrier;
    [ObservableProperty] private DateTime? _receivingDate = BeijingTime.Today;
    [ObservableProperty] private string _code = string.Empty;
    [ObservableProperty] private string _headerTaxMode = string.Empty;
    [ObservableProperty] private string _carrierCostText = "0";
    [ObservableProperty] private string _otherCostText = "0";
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private HistoryReceiptOption? _selectedHistoryReceipt;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isLoadingPrices;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private bool _isUncertainLocked;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _statusBanner = string.Empty;

    public bool IsReturn => InboundDomainHelper.IsReturnType(SelectedType);
    public bool IsSupplierMode => !IsReturn;
    public string PartnerRoleLabel => IsReturn ? "退货客户" : "供应商";
    public string SelectedPartnerId => IsReturn ? (SelectedCustomer?.Id ?? string.Empty) : (SelectedSupplier?.Id ?? string.Empty);
    public string SelectedPartnerName => IsReturn ? (SelectedCustomer?.Name ?? string.Empty) : (SelectedSupplier?.Name ?? string.Empty);
    public string SelectedPartnerDefaultTaxMode => TaxModes.NormalizePartnerDefault(
        IsReturn ? SelectedCustomer?.DefaultTaxMode : SelectedSupplier?.DefaultTaxMode);
    public string PartnerTaxBadgeText => $"档案：{TaxModes.PartnerLabel(SelectedPartnerDefaultTaxMode)}";
    public bool NeedsExplicitTaxConfirm => HasPartner && TaxModes.PartnerRequiresExplicitConfirm(SelectedPartnerDefaultTaxMode);
    public bool ShowTaxUnselectedBanner => NeedsExplicitTaxConfirm && !TaxModes.IsExplicitDocumentMode(HeaderTaxMode);
    public string TaxUnselectedBannerText => string.Equals(SelectedPartnerDefaultTaxMode, TaxModes.Unset, StringComparison.Ordinal)
        ? $"该{PartnerRoleLabel}尚未设置默认计税方式，请明确选择本单「含税」或「未税」（提交时可一键补全档案）。"
        : $"该{PartnerRoleLabel}为「混合（按单确认）」，请明确选择本单「含税」或「未税」。";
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
    public bool HasPartner => !string.IsNullOrWhiteSpace(SelectedPartnerId);
    public bool HasRecentSuppliers => IsSupplierMode && RecentSuppliers.Count > 0;
    public bool HasHistoryReceipts => HistoryReceipts.Count > 0;
    public bool HasPartnerMaterials => PartnerMaterials.Count > 0;

    public bool IsStep0 => ActiveStep == 0;
    public bool IsStep1 => ActiveStep == 1;
    public bool IsStep2 => ActiveStep == 2;
    public bool CanAdvanceFromStep0 => HasPartner;
    public bool CanAdvanceFromStep1 => Lines.Count > 0;
    public int LinesCount => Lines.Count;
    public string NextToStep2Text => Lines.Count > 0 ? $"下一步：填数量和单价（已选 {Lines.Count} 种）→" : "请先选至少 1 种货物";
    public bool CanSubmit => !IsSubmitting && !IsUploading && !IsUncertainLocked;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasStatusBanner => !string.IsNullOrWhiteSpace(StatusBanner);

    public decimal TotalAmount => Lines.Sum(l => l.LineAmount);
    public decimal TaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public int UnpricedCount => Lines.Count(l => l.Price <= 0m);
    public bool HasUnpriced => UnpricedCount > 0;
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalAmount)}";
    public string TaxableAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TaxableAmount)}";
    public string UnpricedText => $"还有 {UnpricedCount} 种未填单价";
    public string TaxModeBadgeText => !TaxModes.IsExplicitDocumentMode(HeaderTaxMode)
        ? "本单计税：待选择"
        : (IsHeaderTaxExcluded ? "本单未税（不入票池）" : "本单含税（入票池）");
    public string ReceivingDateDisplay => ReceivingDate.HasValue ? BeijingTime.FormatDate(ReceivingDate.Value) : "-";

    public event Action<string>? SavedSucceeded;

    public InboundFastViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        bool canEditSupplier = false,
        bool canEditCustomer = false)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _canEditSupplier = canEditSupplier;
        _canEditCustomer = canEditCustomer;

        MaterialSearch = new OutboundMaterialSearchViewModel(
            _apiClient,
            id => Lines.Any(l => string.Equals(l.MaterialId, id, StringComparison.Ordinal)),
            ToggleMaterialOption)
        {
            FrequentLabel = IsReturn ? "常退货物" : "常供货物"
        };

        Lines.CollectionChanged += (_, _) =>
        {
            SyncMaterialSearchPickedFlags();
            OnPropertyChanged(nameof(LinesCount));
            OnPropertyChanged(nameof(NextToStep2Text));
            NotifySummary();
        };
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
            var entTask = _apiClient.GetOperatingEntityOptionsAsync("active");
            var carTask = _apiClient.GetCarriersAsync(1, 100);
            var recentTask = SafeGetRecentSuppliersAsync();
            await Task.WhenAll(supTask, cusTask, entTask, carTask, recentTask);

            Suppliers.Clear();
            foreach (var s in await supTask) Suppliers.Add(s);

            Customers.Clear();
            foreach (var c in await cusTask) Customers.Add(c);

            OperatingEntities.Clear();
            foreach (var e in await entTask) OperatingEntities.Add(e);
            ApplyDefaultOperatingEntity(null);

            Carriers.Clear();
            Carriers.Add(new CarrierItem { Id = string.Empty, Name = "无承运商" });
            foreach (var c in (await carTask).List) Carriers.Add(c);
            SelectedCarrier = Carriers[0];

            RecentSuppliers.Clear();
            foreach (var rs in await recentTask) RecentSuppliers.Add(rs);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载基础资料失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            _initializing = false;
            IsLoading = false;
            NotifyPartnerChanged();
        }
    }

    private async Task<IReadOnlyList<InboundRecentSupplierItem>> SafeGetRecentSuppliersAsync()
    {
        try
        {
            return await _apiClient.GetInboundRecentSuppliersAsync(days: 5, limit: 6);
        }
        catch
        {
            return [];
        }
    }

    partial void OnActiveStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStep0));
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        MaterialSearch.SetStepActive(value == 1);
    }

    partial void OnSelectedTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsReturn));
        OnPropertyChanged(nameof(IsSupplierMode));
        OnPropertyChanged(nameof(PartnerRoleLabel));
        OnPropertyChanged(nameof(HasRecentSuppliers));
        MaterialSearch.FrequentLabel = IsReturn ? "常退货物" : "常供货物";
        if (!_initializing)
        {
            if (IsReturn) SelectedSupplier = null;
            else SelectedCustomer = null;
            ResetAutoFetchedPrices();
            NotifyPartnerChanged();
            _ = LoadPartnerContextAsync();
        }
    }

    partial void OnSelectedSupplierChanged(SupplierItem? value)
    {
        if (!_initializing)
        {
            if (value is not null)
            {
                ApplyDefaultTaxMode(value.DefaultTaxMode);
                ApplyDefaultOperatingEntity(value.OperatingEntityId);
            }
            else
            {
                HeaderTaxMode = string.Empty;
            }
            ResetAutoFetchedPrices();
            NotifyPartnerChanged();
            _ = LoadPartnerContextAsync();
        }
    }

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        if (!_initializing)
        {
            if (value is not null)
            {
                ApplyDefaultTaxMode(value.DefaultTaxMode);
                ApplyDefaultOperatingEntity(value.OperatingEntityId);
            }
            else
            {
                HeaderTaxMode = string.Empty;
            }
            ResetAutoFetchedPrices();
            NotifyPartnerChanged();
            _ = LoadPartnerContextAsync();
        }
    }

    partial void OnHeaderTaxModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsHeaderTaxIncluded));
        OnPropertyChanged(nameof(IsHeaderTaxExcluded));
        OnPropertyChanged(nameof(HeaderTaxIncluded));
        OnPropertyChanged(nameof(TaxModeBadgeText));
        OnPropertyChanged(nameof(ShowTaxUnselectedBanner));
        if (_initializing) return;
        if (TaxModes.IsExplicitDocumentMode(value))
        {
            var included = string.Equals(value, TaxModes.Included, StringComparison.Ordinal);
            foreach (var line in Lines) line.TaxIncluded = included;
        }
        NotifySummary();
    }

    partial void OnReceivingDateChanged(DateTime? value) => OnPropertyChanged(nameof(ReceivingDateDisplay));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnStatusBannerChanged(string value) => OnPropertyChanged(nameof(HasStatusBanner));
    partial void OnIsSubmittingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSubmit));
        MaterialSearch.CanInteract = CanSubmit;
    }

    partial void OnIsUploadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSubmit));
        MaterialSearch.CanInteract = CanSubmit;
    }

    partial void OnIsUncertainLockedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSubmit));
        MaterialSearch.CanInteract = CanSubmit;
    }

    private void ResetAutoFetchedPrices()
    {
        foreach (var l in Lines) l.PriceAutoFetched = false;
    }

    private void ApplyDefaultTaxMode(string? mode)
    {
        var norm = TaxModes.NormalizePartnerDefault(mode);
        HeaderTaxMode = norm is TaxModes.Included or TaxModes.Excluded ? norm : string.Empty;
    }

    private void ApplyDefaultOperatingEntity(string? preferredId)
    {
        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            var match = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, preferredId, StringComparison.Ordinal));
            if (match is not null)
            {
                SelectedOperatingEntity = match;
                return;
            }
        }
        if (SelectedOperatingEntity is null && OperatingEntities.Count > 0)
        {
            SelectedOperatingEntity = OperatingEntities.FirstOrDefault(e => e.IsDefault && string.Equals(e.Status, "active", StringComparison.OrdinalIgnoreCase))
                                      ?? OperatingEntities[0];
        }
    }

    private void NotifyPartnerChanged()
    {
        OnPropertyChanged(nameof(SelectedPartnerId));
        OnPropertyChanged(nameof(SelectedPartnerName));
        OnPropertyChanged(nameof(SelectedPartnerDefaultTaxMode));
        OnPropertyChanged(nameof(PartnerTaxBadgeText));
        OnPropertyChanged(nameof(NeedsExplicitTaxConfirm));
        OnPropertyChanged(nameof(ShowTaxUnselectedBanner));
        OnPropertyChanged(nameof(TaxUnselectedBannerText));
        OnPropertyChanged(nameof(HasPartner));
        OnPropertyChanged(nameof(HasRecentSuppliers));
        OnPropertyChanged(nameof(CanAdvanceFromStep0));
    }

    private void NotifySummary()
    {
        OnPropertyChanged(nameof(CanAdvanceFromStep1));
        OnPropertyChanged(nameof(TotalAmount));
        OnPropertyChanged(nameof(TaxableAmount));
        OnPropertyChanged(nameof(UnpricedCount));
        OnPropertyChanged(nameof(HasUnpriced));
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(TaxableAmountText));
        OnPropertyChanged(nameof(UnpricedText));
    }

    [RelayCommand]
    private void SelectRecentSupplier(InboundRecentSupplierItem? item)
    {
        if (item is null || IsReturn) return;
        var match = Suppliers.FirstOrDefault(s => string.Equals(s.Id, item.SupplierId, StringComparison.Ordinal));
        if (match is null)
        {
            match = new SupplierItem
            {
                Id = item.SupplierId,
                Name = item.SupplierName,
                Code = item.SupplierCode,
                DefaultTaxMode = item.DefaultTaxMode,
                OperatingEntityId = item.OperatingEntityId,
                OperatingEntityName = item.OperatingEntityName,
                OperatingEntityShortName = item.OperatingEntityShortName
            };
            Suppliers.Insert(0, match);
        }
        SelectedSupplier = match;
        ApplyDefaultTaxMode(item.DefaultTaxMode);
        ApplyDefaultOperatingEntity(item.OperatingEntityId);
        StatusBanner = $"已快选常用供应商：{item.SupplierName}";
    }

    private async Task LoadPartnerContextAsync()
    {
        var seq = ++_historySeq;
        HistoryReceipts.Clear();
        PartnerMaterials.Clear();
        SelectedHistoryReceipt = null;
        OnPropertyChanged(nameof(HasHistoryReceipts));
        OnPropertyChanged(nameof(HasPartnerMaterials));

        var pid = SelectedPartnerId;
        if (string.IsNullOrWhiteSpace(pid))
        {
            MaterialSearch.ClearForNoCustomer();
            return;
        }

        MaterialSearch.BeginCustomerFrequentLoad();
        try
        {
            var histTask = _apiClient.GetInboundReceiptsAsync(new InboundReceiptsQuery
            {
                Page = 1,
                Size = 10,
                Type = SelectedType,
                SupplierId = IsReturn ? null : pid,
                CustomerId = IsReturn ? pid : null
            });
            var matTask = _apiClient.GetInboundPartnerMaterialsAsync(
                SelectedType,
                IsReturn ? null : pid,
                IsReturn ? pid : null,
                limit: 80);

            await Task.WhenAll(histTask, matTask);
            if (seq != _historySeq) return;

            foreach (var r in (await histTask).List)
            {
                if (r.Materials is not { Count: > 0 }) continue;
                var d = BeijingTime.FormatDate(r.ReceivingDate > 0 ? r.ReceivingDate : r.CreatedAt);
                HistoryReceipts.Add(new HistoryReceiptOption(r, $"{r.Code}（{d} · {r.Materials.Count} 项）"));
            }

            var partnerMats = await matTask;
            foreach (var pm in partnerMats) PartnerMaterials.Add(pm);
            MaterialSearch.CompletePartnerFrequentLoad(partnerMats, succeeded: true);

            OnPropertyChanged(nameof(HasHistoryReceipts));
            OnPropertyChanged(nameof(HasPartnerMaterials));
        }
        catch
        {
            if (seq == _historySeq)
            {
                MaterialSearch.CompletePartnerFrequentLoad([], succeeded: false);
            }
        }
    }

    private void SyncMaterialSearchPickedFlags()
    {
        var pickedIds = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        MaterialSearch.SyncPickedFlags(pickedIds);
    }

    [RelayCommand]
    private void GoStep(string? stepText)
    {
        if (!int.TryParse(stepText, out var target)) return;
        ErrorMessage = string.Empty;
        if (target == 0)
        {
            ActiveStep = 0;
            return;
        }
        if (!ValidateStep0())
        {
            ActiveStep = 0;
            return;
        }
        if (target == 2)
        {
            if (Lines.Count == 0)
            {
                ErrorMessage = "请至少选择一种入库货物。";
                ActiveStep = 1;
                return;
            }
            ActiveStep = 2;
            return;
        }
        ActiveStep = target;
    }

    private bool ValidateStep0()
    {
        if (!HasPartner)
        {
            ErrorMessage = $"请先选择{PartnerRoleLabel}。";
            return false;
        }
        if (!ReceivingDate.HasValue)
        {
            ErrorMessage = "请选择入库日期。";
            return false;
        }
        var dateStr = BeijingTime.FormatDate(ReceivingDate.Value);
        var todayStr = BeijingTime.FormatDate(BeijingTime.Today);
        if (string.CompareOrdinal(dateStr, todayStr) > 0)
        {
            ErrorMessage = "入库日期不能超过今天。";
            return false;
        }
        if (!TaxModes.IsExplicitDocumentMode(HeaderTaxMode))
        {
            ErrorMessage = $"该{PartnerRoleLabel}尚未设置明确默认计税方式（或为混合计税），请先选择本单「含税」或「未税」。";
            return false;
        }
        return true;
    }

    private void ToggleMaterialOption(FrequentMaterialOptionVm? option)
    {
        if (option is null || !CanSubmit) return;
        var existing = Lines.FirstOrDefault(l => string.Equals(l.MaterialId, option.MaterialId, StringComparison.Ordinal));
        if (existing is not null)
        {
            Lines.Remove(existing);
            StatusBanner = $"已取消选择「{option.Name}」。";
        }
        else
        {
            Lines.Add(new FastInboundLineVm(option.MaterialId, option.Name, option.Model, option.Specification, option.Unit, null, 0m, HeaderTaxIncluded, NotifySummary));
            ErrorMessage = string.Empty;
            StatusBanner = string.IsNullOrWhiteSpace(option.Model)
                ? $"已选上「{option.Name}」。"
                : $"已选上「{option.Name}（{option.Model}）」。";
        }
    }

    [RelayCommand]
    private void TogglePartnerMaterial(InboundPartnerMaterialItem? item)
    {
        if (item is null) return;
        var existing = Lines.FirstOrDefault(l => string.Equals(l.MaterialId, item.MaterialId, StringComparison.Ordinal));
        if (existing is not null)
        {
            Lines.Remove(existing);
        }
        else
        {
            Lines.Add(new FastInboundLineVm(item.MaterialId, item.Name, item.Model, item.Specification, item.Unit, null, 0m, HeaderTaxIncluded, NotifySummary));
        }
        NotifySummary();
    }

    [RelayCommand]
    private void CopyHistoryReceipt()
    {
        var opt = SelectedHistoryReceipt;
        if (opt is null) return;
        var existing = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        var added = 0;
        foreach (var m in opt.Receipt.Materials ?? [])
        {
            if (string.IsNullOrWhiteSpace(m.Id) || existing.Contains(m.Id)) continue;
            var qty = m.EffectiveQuantity;
            Lines.Add(new FastInboundLineVm(m.Id, m.Name, m.Model, m.Specification, m.Unit, qty > 0m ? qty : null, 0m, HeaderTaxIncluded, NotifySummary));
            added++;
        }
        SelectedHistoryReceipt = null;
        StatusBanner = added > 0 ? $"已复制 {added} 种货物，请在下一步自行填写或选用单价" : "该历史单中的货物均已选中";
        NotifySummary();
    }

    [RelayCommand]
    private void RemoveLine(FastInboundLineVm? line)
    {
        if (line is null) return;
        Lines.Remove(line);
        NotifySummary();
    }

    [RelayCommand]
    private void ClearLines()
    {
        Lines.Clear();
        NotifySummary();
    }

    [RelayCommand]
    public Task FetchReferencePricesManualAsync() => FetchReferencePricesAsync(manual: true);

    public async Task FetchReferencePricesAsync(bool manual)
    {
        if (!manual)
        {
            return;
        }
        if (!HasPartner)
        {
            ErrorMessage = $"请先选择{PartnerRoleLabel}。";
            return;
        }

        var targets = Lines.Where(l => l.Price <= 0m).ToList();

        if (targets.Count == 0)
        {
            if (manual)
            {
                StatusBanner = Lines.Count == 0 ? "请先选择货物" : "所有货物均已填写单价";
            }
            return;
        }

        var seq = ++_priceSeq;
        IsLoadingPrices = true;
        try
        {
            var refs = await _apiClient.GetInboundLatestPricesAsync(new InboundLatestPricesRequest
            {
                Type = SelectedType,
                SupplierId = IsReturn ? null : SelectedSupplier!.Id,
                CustomerId = IsReturn ? SelectedCustomer!.Id : null,
                MaterialIds = targets.Select(l => l.MaterialId).Distinct(StringComparer.Ordinal).ToList()
            });
            if (seq != _priceSeq) return;

            var map = refs.ToDictionary(x => x.MaterialId, StringComparer.Ordinal);
            var filled = 0;
            foreach (var line in targets)
            {
                line.PriceAutoFetched = true;
                if (map.TryGetValue(line.MaterialId, out var info) && info.Price > 0m && line.Price <= 0m)
                {
                    line.ApplyReferencePrice(info, allowTaxOverride: !NeedsExplicitTaxConfirm);
                    filled++;
                }
            }

            if (filled > 0)
            {
                StatusBanner = $"已带入 {filled} 种货物的往来参考单价";
            }
            else if (manual)
            {
                StatusBanner = "暂无可带入的历史参考单价";
            }
            NotifySummary();
        }
        catch (Exception ex)
        {
            if (manual) ErrorMessage = $"查询参考价失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            if (seq == _priceSeq) IsLoadingPrices = false;
        }
    }

    public async Task<IReadOnlyList<PriceHistoryTagItem>> LoadLinePriceHistoryAsync(
        FastInboundLineVm? line,
        CancellationToken ct = default)
    {
        if (line is null || !HasPartner)
        {
            return [];
        }
        var list = await _apiClient.GetInboundPriceHistoryAsync(
            SelectedType,
            line.MaterialId,
            IsReturn ? null : SelectedSupplier?.Id,
            IsReturn ? SelectedCustomer?.Id : null,
            ct);
        return list.Select(PriceHistoryTagItem.FromInboundPrice).ToList();
    }

    public void ApplyHistoricalPrice(FastInboundLineVm? line, PriceHistoryTagItem? tag)
    {
        if (!CanSubmit || line is null || tag is null) return;
        line.SetPrice(tag.Price);
        ErrorMessage = string.Empty;
        StatusBanner = $"已将「{line.Name}」入库单价设为 ¥{OutboundDomainHelper.FormatMoney3(tag.Price)}。";
    }

    public async Task<bool> DeleteHistoricalPriceAsync(FastInboundLineVm? line, PriceHistoryTagItem? tag)
    {
        if (!CanSubmit || line is null || tag is null || !tag.CanDelete || !IsReturn)
        {
            return false;
        }
        var customerId = !string.IsNullOrWhiteSpace(tag.PartnerId)
            ? tag.PartnerId
            : (SelectedCustomer?.Id ?? string.Empty);
        if (string.IsNullOrWhiteSpace(customerId))
        {
            return false;
        }

        var priceStr = OutboundDomainHelper.FormatMoney3(tag.Price);
        if (!_dialogs.Confirm("删除价格确认", $"确认永久删除物料「{line.Name}」的历史单价 ¥{priceStr} 吗？", warning: true))
        {
            return false;
        }

        ErrorMessage = string.Empty;
        try
        {
            await _apiClient.DeleteMaterialPriceAsync(line.MaterialId, customerId, tag.Price);
            StatusBanner = $"已删除「{line.Name}」的历史单价 ¥{priceStr}。";
            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"删除历史单价失败：{ApiErrorFormatter.Format(ex)}";
            return false;
        }
    }

    [RelayCommand]
    private async Task UploadAnnexFilesAsync()
    {
        var files = _dialogs.PickImageFiles("上传送货单 / 退货单照片（支持多选）");
        if (files is null || files.Count == 0) return;
        await UploadFilesInternalAsync(files);
    }

    private static readonly HashSet<string> AllowedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp"
    };

    public async Task HandleDroppedFilesAsync(IReadOnlyList<string> files)
    {
        if (files.Count == 0) return;
        var validImages = files.Where(f => AllowedImageExtensions.Contains(System.IO.Path.GetExtension(f))).ToList();
        if (validImages.Count == 0)
        {
            ErrorMessage = "仅支持拖入图片格式文件（PNG/JPG/JPEG/BMP/GIF/WEBP）。";
            return;
        }
        if (validImages.Count < files.Count)
        {
            StatusBanner = $"已自动忽略 {files.Count - validImages.Count} 个非图片文件。";
        }
        await UploadFilesInternalAsync(validImages);
    }

    private async Task UploadFilesInternalAsync(IReadOnlyList<string> files)
    {
        if (IsUploading) return;
        IsUploading = true;
        ErrorMessage = string.Empty;
        try
        {
            foreach (var f in files)
            {
                if (Attachments.Count >= 10)
                {
                    _dialogs.ShowWarning("附件数量上限", "单张入库单最多上传 10 张单据照片。");
                    break;
                }
                var url = await _apiClient.UploadScopedImageAsync(f, ClientConstants.InboundReceiptImageScope);
                if (!Attachments.Any(a => string.Equals(a.Reference, url, StringComparison.Ordinal)))
                {
                    Attachments.Add(AttachmentItemModel.FromReference(url));
                }
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"上传照片失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsUploading = false;
        }
    }

    [RelayCommand]
    private void PreviewAttachment(AttachmentItemModel? item)
    {
        if (item is null) return;
        _dialogs.ShowAttachments("送货单 / 退货单照片预览", Attachments.Select(a => a.Reference).ToList());
    }

    [RelayCommand]
    private void RemoveAttachment(AttachmentItemModel? item)
    {
        if (item is null) return;
        Attachments.Remove(item);
    }

    [RelayCommand]
    private void UnlockUncertainSubmit()
    {
        IsUncertainLocked = false;
        StatusBanner = "已解锁提交，请确认入库单列表中尚未入账后再重新提交。";
    }

    [RelayCommand]
    public async Task SubmitAsync()
    {
        if (!CanSubmit) return;
        ErrorMessage = string.Empty;

        if (!ValidateStep0())
        {
            ActiveStep = 0;
            return;
        }
        if (Lines.Count == 0)
        {
            ErrorMessage = "请至少选择一种入库货物。";
            ActiveStep = 1;
            return;
        }

        for (var i = 0; i < Lines.Count; i++)
        {
            var l = Lines[i];
            if (l.HasInvalidQuantity)
            {
                ErrorMessage = $"第 {i + 1} 行「{l.Name}」实收数量格式无效（仅支持非负数字）。";
                ActiveStep = 2;
                return;
            }
            if (l.Quantity is null || l.Quantity <= 0m)
            {
                ErrorMessage = l.Quantity is null
                    ? $"请填写第 {i + 1} 行「{l.Name}」的实收数量。"
                    : $"第 {i + 1} 行「{l.Name}」实收数量必须大于 0。";
                ActiveStep = 2;
                return;
            }
            if (l.HasInvalidPrice)
            {
                ErrorMessage = $"第 {i + 1} 行「{l.Name}」单价格式无效（仅支持非负数字）。";
                ActiveStep = 2;
                return;
            }
            if (l.Price < 0m)
            {
                ErrorMessage = $"第 {i + 1} 行「{l.Name}」单价不能小于 0。";
                ActiveStep = 2;
                return;
            }
        }

        if (!TryParseNonNegative(CarrierCostText, out var carrierCost))
        {
            ErrorMessage = "运费必须为大于或等于 0 的数字。";
            ActiveStep = 0;
            return;
        }
        if (!TryParseNonNegative(OtherCostText, out var otherCost))
        {
            ErrorMessage = "其他费用必须为大于或等于 0 的数字。";
            ActiveStep = 0;
            return;
        }

        string? savePartnerDefaultMode = null;
        if (NeedsExplicitTaxConfirm)
        {
            var includedLines = Lines.Where(l => l.TaxIncluded).ToList();
            var excludedLines = Lines.Where(l => !l.TaxIncluded).ToList();
            var taxConfirm = _dialogs.ShowTaxConfirmDialog(new TaxConfirmRequest(
                PartnerKindLabel: IsReturn ? "客户" : "供应商",
                PartnerName: SelectedPartnerName,
                PartnerDefaultTaxMode: SelectedPartnerDefaultTaxMode,
                HeaderTaxMode: HeaderTaxMode,
                IncludedLineCount: includedLines.Count,
                ExcludedLineCount: excludedLines.Count,
                IncludedAmount: includedLines.Sum(l => l.LineAmount),
                ExcludedAmount: excludedLines.Sum(l => l.LineAmount),
                CanSavePartnerDefault: IsReturn ? _canEditCustomer : _canEditSupplier,
                ConfirmButtonText: "确认录单并入账"));
            if (!taxConfirm.Confirmed) return;
            savePartnerDefaultMode = taxConfirm.SavePartnerDefaultMode;
        }

        IsSubmitting = true;
        try
        {
            var created = await _apiClient.FastAddInboundReceiptAsync(new InboundFastRequest
            {
                Code = string.IsNullOrWhiteSpace(Code) ? null : Code.Trim(),
                Type = SelectedType,
                SupplierId = IsReturn ? null : SelectedSupplier!.Id,
                CustomerId = IsReturn ? SelectedCustomer!.Id : null,
                OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                ReceivingDate = BeijingTime.FormatDate(ReceivingDate!.Value),
                TaxMode = HeaderTaxMode,
                CarrierId = string.IsNullOrWhiteSpace(SelectedCarrier?.Id) ? null : SelectedCarrier.Id,
                CarrierCost = carrierCost,
                OtherCost = otherCost,
                Annex = Attachments.Select(a => a.Reference).ToList(),
                Remark = Remark?.Trim() ?? string.Empty,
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
                    SelectedPartnerId,
                    SelectedPartnerName,
                    savePartnerDefaultMode);
            }
            SavedSucceeded?.Invoke(created.Code);
        }
        catch (Exception ex) when (ApiErrorFormatter.IsUncertainWriteError(ex))
        {
            IsUncertainLocked = true;
            ErrorMessage = $"网络或服务异常导致一步入账结果未确认：{ApiErrorFormatter.Format(ex)} 为防止重复记账已锁定按钮，请先刷新入库单列表核对。";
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

    public void Dispose() => MaterialSearch.Dispose();
}
