using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Outbound;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public sealed partial class InboundFastLineVm : ObservableObject
{
    private readonly Action _onChanged;
    private bool _syncing;

    public string MaterialId { get; }
    public string Name { get; }
    public string Model { get; }
    public string Specification { get; }
    public string Unit { get; }

    [ObservableProperty] private decimal? _quantity;
    [ObservableProperty] private string _quantityText = string.Empty;
    [ObservableProperty] private decimal _price;
    [ObservableProperty] private string _priceText = string.Empty;
    [ObservableProperty] private bool _taxIncluded = true;
    [ObservableProperty] private string _refPriceHint = "暂无历史价";

    public bool HasInvalidQuantity { get; private set; }
    public bool HasInvalidPrice { get; private set; }
    public string TitleDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SubDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";
    public decimal LineAmount => (Quantity ?? 0m) * Price;
    public string SubtotalText => $"¥{OutboundDomainHelper.FormatMoney3(LineAmount)}";
    public bool IsUnpriced => Price <= 0m;

    public InboundFastLineVm(string materialId, string name, string model, string specification, string unit, decimal? quantity, decimal price, bool taxIncluded, Action onChanged)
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

    public void ApplyLatestPrice(InboundLatestPriceItem info)
    {
        if (info.Price > 0m)
        {
            RefPriceHint = $"参考 ¥{OutboundDomainHelper.FormatMoney3(info.Price)} ({BeijingTime.FormatDate(info.LastDate)})";
            if (Price <= 0m)
            {
                _syncing = true;
                HasInvalidPrice = false;
                Price = info.Price;
                PriceText = info.Price.ToString("0.###", CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(info.TaxMode))
                {
                    TaxIncluded = !string.Equals(info.TaxMode, TaxModes.Excluded, StringComparison.Ordinal);
                }
                _syncing = false;
                Notify();
            }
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

    partial void OnQuantityTextChanged(string value)
    {
        if (_syncing) return;
        _syncing = true;
        var t = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(t)) { HasInvalidQuantity = false; Quantity = null; }
        else if (MoneyPrecision.TryParseStrictDecimal(t, out var p)) { HasInvalidQuantity = false; Quantity = p; }
        else { HasInvalidQuantity = true; Quantity = null; }
        _syncing = false;
        Notify();
    }

    partial void OnPriceTextChanged(string value)
    {
        if (_syncing) return;
        _syncing = true;
        var t = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(t)) { HasInvalidPrice = false; Price = 0m; }
        else if (MoneyPrecision.TryParseStrictDecimal(t, out var p)) { HasInvalidPrice = false; Price = p; }
        else { HasInvalidPrice = true; }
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
/// 财务一步带价极速入库补录弹窗 ViewModel（直达已核验入账，含参考价自动带入、二态计税确认与防重锁）。
/// </summary>
public sealed partial class InboundFastViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly bool _canEditSupplier;
    private readonly bool _canEditCustomer;
    private bool _initializing;

    public IReadOnlyList<string> TypeOptions { get; } = InboundTypes.Creatable;
    public ObservableCollection<SupplierItem> Suppliers { get; } = [];
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<CarrierItem> Carriers { get; } = [];
    public ObservableCollection<InboundRecentSupplierItem> RecentSuppliers { get; } = [];
    public ObservableCollection<InboundPartnerMaterialItem> PartnerMaterials { get; } = [];
    public ObservableCollection<InboundFastLineVm> Lines { get; } = [];
    public ObservableCollection<VoucherAnnexItemVm> Attachments { get; } = [];

    [ObservableProperty] private string _selectedType = InboundTypes.Purchase;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private CarrierItem? _selectedCarrier;
    [ObservableProperty] private string _receivingDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _code = string.Empty;
    [ObservableProperty] private string _headerTaxMode = string.Empty;
    [ObservableProperty] private string _carrierCostText = "0";
    [ObservableProperty] private string _otherCostText = "0";
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private bool _isUncertainLocked;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public bool IsReturn => InboundDomainHelper.IsReturnType(SelectedType);
    public bool IsSupplierMode => !IsReturn;
    public string PartnerRoleLabel => IsReturn ? "退货客户" : "供应商";
    public string SelectedPartnerId => IsReturn ? (SelectedCustomer?.Id ?? string.Empty) : (SelectedSupplier?.Id ?? string.Empty);
    public string SelectedPartnerName => IsReturn ? (SelectedCustomer?.Name ?? string.Empty) : (SelectedSupplier?.Name ?? string.Empty);
    public string SelectedPartnerDefaultTaxMode => TaxModes.NormalizePartnerDefault(
        IsReturn ? SelectedCustomer?.DefaultTaxMode : SelectedSupplier?.DefaultTaxMode);
    public string PartnerTaxBadgeText => string.IsNullOrEmpty(SelectedPartnerId)
        ? "请先选择往来单位"
        : $"档案计税：{TaxModes.PartnerLabel(SelectedPartnerDefaultTaxMode)}";
    public bool IsHeaderTaxIncluded => string.Equals(HeaderTaxMode, TaxModes.Included, StringComparison.Ordinal);
    public bool IsHeaderTaxExcluded => string.Equals(HeaderTaxMode, TaxModes.Excluded, StringComparison.Ordinal);
    public bool HasRecentSuppliers => IsSupplierMode && RecentSuppliers.Count > 0;
    public bool HasPartnerMaterials => PartnerMaterials.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool CanSubmit => !IsSubmitting && !IsUploading && !IsUncertainLocked;

    public decimal TotalMaterialAmount => Lines.Sum(l => l.LineAmount);
    public decimal TotalTaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalMaterialAmount)}";
    public string TotalTaxableText => $"¥{OutboundDomainHelper.FormatMoney3(TotalTaxableAmount)}";
    public string AnnexSummaryText => Attachments.Count > 0 ? $"已上传 {Attachments.Count} 张照片" : "暂未上传照片";

    public event Action<bool>? RequestClose;

    public InboundFastViewModel(
        IWmsApiClient apiClient,
        ILinuxDialogService dialogs,
        bool canEditSupplier = false,
        bool canEditCustomer = false)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _canEditSupplier = canEditSupplier;
        _canEditCustomer = canEditCustomer;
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
            var carTask = _apiClient.GetCarriersAsync(page: 1, size: 100);
            var recTask = SafeGetRecentSuppliersAsync();
            await Task.WhenAll(supTask, cusTask, entTask, carTask, recTask);

            Suppliers.Clear();
            foreach (var s in await supTask) Suppliers.Add(s);

            Customers.Clear();
            foreach (var c in await cusTask) Customers.Add(c);

            OperatingEntities.Clear();
            foreach (var e in await entTask) OperatingEntities.Add(e);
            SelectedOperatingEntity = OperatingEntities.FirstOrDefault(e => e.IsDefault) ?? OperatingEntities.FirstOrDefault();

            Carriers.Clear();
            Carriers.Add(new CarrierItem { Id = string.Empty, Name = "无承运商" });
            foreach (var car in (await carTask).List ?? []) Carriers.Add(car);
            SelectedCarrier = Carriers[0];

            RecentSuppliers.Clear();
            foreach (var rs in await recTask) RecentSuppliers.Add(rs);
            OnPropertyChanged(nameof(HasRecentSuppliers));
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载基础资料失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
            _initializing = false;
        }
    }

    private async Task<IReadOnlyList<InboundRecentSupplierItem>> SafeGetRecentSuppliersAsync()
    {
        try { return await _apiClient.GetInboundRecentSuppliersAsync(days: 15, limit: 6); }
        catch { return []; }
    }

    partial void OnSelectedTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsReturn));
        OnPropertyChanged(nameof(IsSupplierMode));
        OnPropertyChanged(nameof(PartnerRoleLabel));
        OnPropertyChanged(nameof(HasRecentSuppliers));
        if (!_initializing)
        {
            SyncPartnerTaxDefault();
            _ = LoadPartnerMaterialsAndPricesAsync();
        }
    }

    partial void OnSelectedSupplierChanged(SupplierItem? value)
    {
        if (!_initializing && value is not null)
        {
            if (!string.IsNullOrWhiteSpace(value.OperatingEntityId))
            {
                var ent = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, value.OperatingEntityId, StringComparison.Ordinal));
                if (ent is not null) SelectedOperatingEntity = ent;
            }
            SyncPartnerTaxDefault();
            _ = LoadPartnerMaterialsAndPricesAsync();
        }
    }

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        if (!_initializing && value is not null)
        {
            if (!string.IsNullOrWhiteSpace(value.OperatingEntityId))
            {
                var ent = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, value.OperatingEntityId, StringComparison.Ordinal));
                if (ent is not null) SelectedOperatingEntity = ent;
            }
            SyncPartnerTaxDefault();
            _ = LoadPartnerMaterialsAndPricesAsync();
        }
    }

    partial void OnHeaderTaxModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsHeaderTaxIncluded));
        OnPropertyChanged(nameof(IsHeaderTaxExcluded));
        if (TaxModes.IsExplicitDocumentMode(value))
        {
            var inc = string.Equals(value, TaxModes.Included, StringComparison.Ordinal);
            foreach (var l in Lines) l.TaxIncluded = inc;
            NotifyTotals();
        }
    }

    partial void OnIsSubmittingChanged(bool value) => OnPropertyChanged(nameof(CanSubmit));
    partial void OnIsUploadingChanged(bool value) => OnPropertyChanged(nameof(CanSubmit));
    partial void OnIsUncertainLockedChanged(bool value) => OnPropertyChanged(nameof(CanSubmit));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void SyncPartnerTaxDefault()
    {
        OnPropertyChanged(nameof(PartnerTaxBadgeText));
        var def = SelectedPartnerDefaultTaxMode;
        HeaderTaxMode = TaxModes.IsExplicitDocumentMode(def) ? def : string.Empty;
    }

    private async Task LoadPartnerMaterialsAndPricesAsync()
    {
        var supId = IsSupplierMode ? SelectedSupplier?.Id : null;
        var cusId = IsReturn ? SelectedCustomer?.Id : null;
        if (string.IsNullOrWhiteSpace(supId) && string.IsNullOrWhiteSpace(cusId))
        {
            PartnerMaterials.Clear();
            OnPropertyChanged(nameof(HasPartnerMaterials));
            return;
        }
        try
        {
            var list = await _apiClient.GetInboundPartnerMaterialsAsync(SelectedType, supId, cusId, limit: 24);
            PartnerMaterials.Clear();
            foreach (var item in list) PartnerMaterials.Add(item);
            OnPropertyChanged(nameof(HasPartnerMaterials));
        }
        catch { }

        await FetchLatestPricesAsync(Lines.Select(l => l.MaterialId).ToList());
    }

    private async Task FetchLatestPricesAsync(IReadOnlyList<string> materialIds)
    {
        if (materialIds.Count == 0 || string.IsNullOrWhiteSpace(SelectedPartnerId)) return;
        try
        {
            var list = await _apiClient.GetInboundLatestPricesAsync(new InboundLatestPricesRequest
            {
                Type = SelectedType,
                SupplierId = IsSupplierMode ? SelectedSupplier?.Id : null,
                CustomerId = IsReturn ? SelectedCustomer?.Id : null,
                MaterialIds = materialIds.ToList()
            });
            var map = list.ToDictionary(x => x.MaterialId, StringComparer.Ordinal);
            foreach (var line in Lines)
            {
                if (map.TryGetValue(line.MaterialId, out var info)) line.ApplyLatestPrice(info);
            }
            NotifyTotals();
        }
        catch { }
    }

    [RelayCommand]
    private void SelectTaxMode(string? mode)
    {
        if (TaxModes.IsExplicitDocumentMode(mode)) HeaderTaxMode = mode!;
    }

    [RelayCommand]
    private void PickRecentSupplier(InboundRecentSupplierItem? recent)
    {
        if (recent is null) return;
        var match = Suppliers.FirstOrDefault(s => string.Equals(s.Id, recent.SupplierId, StringComparison.Ordinal));
        if (match is not null) SelectedSupplier = match;
    }

    [RelayCommand]
    private async Task AddPartnerMaterialAsync(InboundPartnerMaterialItem? item)
    {
        if (item is null) return;
        if (Lines.Any(l => string.Equals(l.MaterialId, item.MaterialId, StringComparison.Ordinal))) return;
        var defaultInc = !string.Equals(HeaderTaxMode, TaxModes.Excluded, StringComparison.Ordinal);
        Lines.Add(new InboundFastLineVm(item.MaterialId, item.Name, item.Model, item.Specification, item.Unit, null, 0m, defaultInc, NotifyTotals));
        await FetchLatestPricesAsync([item.MaterialId]);
        NotifyTotals();
    }

    [RelayCommand]
    private async Task PickMaterialsAsync()
    {
        var existing = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        var picked = await _dialogs.PickMaterialsAsync(existing);
        if (picked is null || picked.Count == 0) return;

        var defaultInc = !string.Equals(HeaderTaxMode, TaxModes.Excluded, StringComparison.Ordinal);
        var addedIds = new List<string>();
        foreach (var m in picked)
        {
            if (Lines.Any(l => string.Equals(l.MaterialId, m.Id, StringComparison.Ordinal))) continue;
            Lines.Add(new InboundFastLineVm(m.Id, m.Name, m.Model, m.Specification, m.Unit, null, 0m, defaultInc, NotifyTotals));
            addedIds.Add(m.Id);
        }
        if (addedIds.Count > 0) await FetchLatestPricesAsync(addedIds);
        NotifyTotals();
    }

    [RelayCommand]
    private async Task QueryPriceHistoryAsync(InboundFastLineVm? line)
    {
        if (line is null || string.IsNullOrWhiteSpace(SelectedPartnerId)) return;
        try
        {
            var hist = await _apiClient.GetInboundPriceHistoryAsync(
                SelectedType,
                line.MaterialId,
                IsSupplierMode ? SelectedSupplier?.Id : null,
                IsReturn ? SelectedCustomer?.Id : null);
            if (hist.Count == 0)
            {
                await _dialogs.ShowInfoAsync("无历史价记录", $"物料「{line.TitleDisplay}」与该{PartnerRoleLabel}暂无历史入库单价。");
                return;
            }
            var top = hist[0];
            var summary = string.Join("\n", hist.Take(6).Select(h =>
                $"• ¥{OutboundDomainHelper.FormatUnitPrice(h.Price)}（{TaxModes.Label(h.TaxMode)}） · {BeijingTime.FormatDate(h.Since)} · 单号 {(string.IsNullOrWhiteSpace(h.OrderCode) ? "—" : h.OrderCode)}"));
            if (await _dialogs.ConfirmAsync($"历史入库单价 · {line.TitleDisplay}", $"{summary}\n\n是否直接采用最新历史价 ¥{OutboundDomainHelper.FormatUnitPrice(top.Price)}？"))
            {
                line.SetPrice(top.Price);
            }
        }
        catch (Exception ex)
        {
            await _dialogs.ShowErrorAsync("查询历史价失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private void RemoveLine(InboundFastLineVm? line)
    {
        if (line is null) return;
        Lines.Remove(line);
        NotifyTotals();
    }

    [RelayCommand]
    private async Task UploadAnnexAsync()
    {
        if (IsUploading) return;
        var paths = await _dialogs.PickImageFilesAsync("选择送货单 / 入库回单照片（支持多选）");
        if (paths is null || paths.Count == 0) return;

        IsUploading = true;
        ErrorMessage = string.Empty;
        try
        {
            var keys = Attachments.Select(a => a.Key).ToList();
            foreach (var p in paths)
            {
                var key = await _apiClient.UploadScopedImageAsync(p, ClientConstants.InboundReceiptImageScope);
                if (!string.IsNullOrWhiteSpace(key)) keys.Add(key);
            }
            RebuildAttachmentItems(keys);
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
    private Task PreviewAnnexAsync(VoucherAnnexItemVm? annex)
        => annex is null ? Task.CompletedTask : _dialogs.ShowAttachmentsAsync("入库回单照片预览", annex.AllKeys, annex.Index);

    [RelayCommand]
    private void RemoveAnnex(VoucherAnnexItemVm? annex)
    {
        if (annex is null) return;
        RebuildAttachmentItems(Attachments.Where(a => !string.Equals(a.Key, annex.Key, StringComparison.Ordinal)).Select(a => a.Key));
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (!CanSubmit) return;
        ErrorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(SelectedPartnerId))
        {
            ErrorMessage = $"请选择{PartnerRoleLabel}。";
            return;
        }
        if (!BeijingTime.TryParseDate(ReceivingDateText?.Trim() ?? string.Empty, out var recDate))
        {
            ErrorMessage = "入库日期格式不正确，请使用 YYYY-MM-DD。";
            return;
        }
        if (!TaxModes.IsExplicitDocumentMode(HeaderTaxMode))
        {
            ErrorMessage = "请明确选择本单计税方式（含税 / 未税）。";
            return;
        }
        if (!TryParseNonNegative(CarrierCostText, out var carrierCost)
            || !TryParseNonNegative(OtherCostText, out var otherCost))
        {
            ErrorMessage = "运费及其他费用必须为大于等于 0 的有效金额。";
            return;
        }
        if (Lines.Count == 0)
        {
            ErrorMessage = "请至少添加 1 种入库物料。";
            return;
        }
        foreach (var l in Lines)
        {
            if (l.HasInvalidQuantity || !l.Quantity.HasValue || l.Quantity.Value <= 0m)
            {
                ErrorMessage = $"物料「{l.TitleDisplay}」的数量必须大于 0。";
                return;
            }
            if (l.HasInvalidPrice || l.Price < 0m)
            {
                ErrorMessage = $"物料「{l.TitleDisplay}」的单价必须为非负数字。";
                return;
            }
        }

        var incCount = Lines.Count(l => l.TaxIncluded);
        var excCount = Lines.Count - incCount;
        var incAmt = Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
        var excAmt = TotalMaterialAmount - incAmt;
        var canSaveDefault = string.Equals(SelectedPartnerDefaultTaxMode, TaxModes.Unset, StringComparison.Ordinal)
                             && (IsReturn ? _canEditCustomer : _canEditSupplier);
        var unpricedCount = Lines.Count(l => l.Price <= 0m);

        var confirm = await _dialogs.ShowTaxConfirmAsync(new LinuxTaxConfirmRequest(
            PartnerKindLabel: PartnerRoleLabel,
            PartnerName: SelectedPartnerName,
            PartnerDefaultTaxMode: SelectedPartnerDefaultTaxMode,
            HeaderTaxMode: HeaderTaxMode,
            IncludedLineCount: incCount,
            ExcludedLineCount: excCount,
            IncludedAmount: incAmt,
            ExcludedAmount: excAmt,
            CanSavePartnerDefault: canSaveDefault,
            ExtraWarning: unpricedCount > 0 ? $"当前仍有 {unpricedCount} 项未定价（单价为 0），将以待补价状态入库，确定继续吗？" : null,
            ConfirmButtonText: "确认一步核验入账"));
        if (!confirm.Confirmed) return;

        IsSubmitting = true;
        try
        {
            await _apiClient.FastAddInboundReceiptAsync(new InboundFastRequest
            {
                Code = string.IsNullOrWhiteSpace(Code) ? null : Code.Trim(),
                Type = SelectedType,
                SupplierId = IsSupplierMode ? SelectedSupplier?.Id : null,
                CustomerId = IsReturn ? SelectedCustomer?.Id : null,
                OperatingEntityId = SelectedOperatingEntity?.Id,
                ReceivingDate = recDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                TaxMode = HeaderTaxMode,
                CarrierId = string.IsNullOrWhiteSpace(SelectedCarrier?.Id) ? null : SelectedCarrier.Id,
                CarrierCost = carrierCost,
                OtherCost = otherCost,
                Annex = Attachments.Select(a => a.Key).ToList(),
                Remark = Remark?.Trim() ?? string.Empty,
                Materials = Lines.Select(l => new InboundPricedMaterial
                {
                    MaterialId = l.MaterialId,
                    Quantity = l.Quantity!.Value,
                    Price = l.Price,
                    TaxMode = l.TaxIncluded ? TaxModes.Included : TaxModes.Excluded
                }).ToList()
            });

            if (!string.IsNullOrWhiteSpace(confirm.SavePartnerDefaultMode))
            {
                try
                {
                    if (IsReturn) await _apiClient.SetCustomerDefaultTaxModeAsync(SelectedPartnerId, confirm.SavePartnerDefaultMode);
                    else await _apiClient.SetSupplierDefaultTaxModeAsync(SelectedPartnerId, confirm.SavePartnerDefaultMode);
                }
                catch { }
            }

            RequestClose?.Invoke(true);
        }
        catch (ApiBusinessException ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        catch (Exception ex)
        {
            IsUncertainLocked = true;
            ErrorMessage = $"网络异常导致结果未确认：{ApiErrorFormatter.Format(ex)}。已锁定提交按钮防止重复入账，请关闭后刷新列表核对。";
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsSubmitting) RequestClose?.Invoke(false);
    }

    private void RebuildAttachmentItems(IEnumerable<string>? keys)
    {
        var list = (keys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        Attachments.Clear();
        for (var i = 0; i < list.Count; i++)
        {
            var fn = Path.GetFileName(list[i].Split('?', '#')[0]);
            Attachments.Add(new VoucherAnnexItemVm(i, list[i], string.IsNullOrWhiteSpace(fn) ? $"照片{i + 1}" : fn, list, Code));
        }
        OnPropertyChanged(nameof(AnnexSummaryText));
    }

    private void NotifyTotals()
    {
        OnPropertyChanged(nameof(TotalMaterialAmount));
        OnPropertyChanged(nameof(TotalTaxableAmount));
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(TotalTaxableText));
    }

    private static bool TryParseNonNegative(string? text, out decimal result)
    {
        var t = (text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(t)) { result = 0m; return true; }
        return MoneyPrecision.TryParseStrictDecimal(t, out result) && result >= 0m;
    }
}
