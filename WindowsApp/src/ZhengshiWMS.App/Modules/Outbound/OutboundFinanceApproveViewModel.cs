using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Outbound;

public sealed partial class FinanceApproveLineVm : ObservableObject
{
    private readonly Action _onChanged;
    private readonly Func<bool> _isReceivableType;

    public string MaterialId { get; }
    public string Name { get; }
    public string Model { get; }
    public string Specification { get; }
    public string Unit { get; }
    public decimal? PlannedQuantity { get; }
    public bool CanEditQuantity { get; }

    [ObservableProperty] private decimal? _quantity;
    [ObservableProperty] private string _quantityText = string.Empty;
    [ObservableProperty] private decimal _price;
    [ObservableProperty] private string _priceText = string.Empty;
    [ObservableProperty] private bool _taxIncluded = true;
    [ObservableProperty] private MaterialLatestPriceItem? _refPrice;
    [ObservableProperty] private bool _autoFilled;

    private bool _syncing;

    public bool HasInvalidQuantity { get; private set; }
    public bool HasInvalidPrice { get; private set; }
    public bool IsAddedOnSite => PlannedQuantity is null;
    public string TitleDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SubDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";
    public decimal LineAmount => (Quantity ?? 0m) * Price;
    public string SubtotalText => $"¥{OutboundDomainHelper.FormatMoney3(LineAmount)}";
    public bool IsUnpricedWarning => _isReceivableType() && Price <= 0m;

    public string DiffHintText
    {
        get
        {
            if (PlannedQuantity is null) return string.Empty;
            if (Quantity is null || Math.Abs(PlannedQuantity.Value - Quantity.Value) > 0.000001m)
            {
                return $"原发 {OutboundDomainHelper.FormatQty(PlannedQuantity.Value)}";
            }
            return string.Empty;
        }
    }

    public bool HasDiffHint => !string.IsNullOrEmpty(DiffHintText);
    public bool IsQtyAnomaly => OutboundDomainHelper.IsQuantityAnomaly(Quantity, RefPrice);

    public int? PriceDiffPercent => OutboundDomainHelper.CalculatePriceDiffPercent(Price, RefPrice);
    public bool IsPriceDeviationWarning => PriceDiffPercent is int pct && Math.Abs(pct) >= 20;
    public string PriceDeviationText => PriceDiffPercent is int pct && Math.Abs(pct) >= 20
        ? $"偏离 {(pct > 0 ? "+" : "")}{pct}%"
        : string.Empty;

    public string ReferenceHintText
    {
        get
        {
            if (RefPrice is { HasPrice: true })
            {
                var src = OutboundDomainHelper.PriceSourceLabel(RefPrice.SourceType);
                var since = BeijingTime.FormatDate(RefPrice.Since);
                return $"{src} ¥{OutboundDomainHelper.FormatMoney3(RefPrice.Price)} ({since})";
            }
            return _isReceivableType() ? "暂无历史价（留空或填 0 暂挂待报价）" : string.Empty;
        }
    }

    public FinanceApproveLineVm(
        string materialId,
        string name,
        string model,
        string specification,
        string unit,
        decimal? plannedQuantity,
        decimal? initialQuantity,
        decimal initialPrice,
        bool taxIncluded,
        bool canEditQuantity,
        Func<bool> isReceivableType,
        Action onChanged)
    {
        MaterialId = materialId;
        Name = name;
        Model = model;
        Specification = specification;
        Unit = unit;
        PlannedQuantity = plannedQuantity;
        CanEditQuantity = canEditQuantity;
        _isReceivableType = isReceivableType;
        _onChanged = onChanged;

        _syncing = true;
        _quantity = initialQuantity;
        _quantityText = initialQuantity.HasValue ? OutboundDomainHelper.FormatQty(initialQuantity.Value) : string.Empty;
        _price = initialPrice;
        _priceText = initialPrice > 0m ? initialPrice.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
        _taxIncluded = taxIncluded;
        _syncing = false;
    }

    public void ApplyReferencePrice(MaterialLatestPriceItem info, bool fillIfZero)
    {
        RefPrice = info;
        if (fillIfZero && Price <= 0m && info.HasPrice && info.Price > 0m)
        {
            _syncing = true;
            HasInvalidPrice = false;
            Price = info.Price;
            PriceText = info.Price.ToString("0.###", CultureInfo.InvariantCulture);
            AutoFilled = true;
            _syncing = false;
        }
        NotifyComputed();
    }

    public void SetPrice(decimal newPrice)
    {
        _syncing = true;
        HasInvalidPrice = false;
        Price = newPrice;
        PriceText = newPrice.ToString("0.###", CultureInfo.InvariantCulture);
        AutoFilled = false;
        _syncing = false;
        NotifyComputed();
        _onChanged();
    }

    public void NotifyTypeChanged() => NotifyComputed();

    partial void OnQuantityChanged(decimal? value)
    {
        if (!_syncing)
        {
            _syncing = true;
            HasInvalidQuantity = false;
            QuantityText = value.HasValue ? OutboundDomainHelper.FormatQty(value.Value) : string.Empty;
            _syncing = false;
        }
        NotifyComputed();
        _onChanged();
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
            AutoFilled = false;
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
            AutoFilled = false;
        }
        else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed))
        {
            HasInvalidPrice = false;
            Price = parsed;
            AutoFilled = false;
        }
        else
        {
            HasInvalidPrice = true;
        }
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
        OnPropertyChanged(nameof(SubtotalText));
        OnPropertyChanged(nameof(IsUnpricedWarning));
        OnPropertyChanged(nameof(DiffHintText));
        OnPropertyChanged(nameof(HasDiffHint));
        OnPropertyChanged(nameof(IsQtyAnomaly));
        OnPropertyChanged(nameof(PriceDiffPercent));
        OnPropertyChanged(nameof(IsPriceDeviationWarning));
        OnPropertyChanged(nameof(PriceDeviationText));
        OnPropertyChanged(nameof(ReferenceHintText));
    }
}

/// <summary>
/// 出库财务左图右表核价入账与退回重签 ViewModel（1:1 对齐 web/src/views/outbound/receipt/components/FinanceApprove.vue）。
/// </summary>
public sealed partial class OutboundFinanceApproveViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly bool _canEditCustomer;
    private readonly HashSet<string> _originalAnnexSet = new(StringComparer.Ordinal);

    public OutboundOrderItem Order { get; }
    public IReadOnlyList<string> OrderTypeOptions { get; } = OutboundTypes.All;
    public ObservableCollection<OperatingEntityOption> OperatingEntityOptions { get; } = [];
    public ObservableCollection<FinanceApproveLineVm> Lines { get; } = [];
    public ObservableCollection<OutboundDispatchSnapshot> RemovedSnapshots { get; } = [];
    public ObservableCollection<string> AnnexList { get; } = [];

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private bool _isRejecting;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private string _selectedType;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private DateTime? _receiptDate;
    [ObservableProperty] private string _headerTaxMode = string.Empty;
    [ObservableProperty] private string _carrierCostText;
    [ObservableProperty] private string _otherCostText;
    [ObservableProperty] private string _remark;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"财务核价入账（左图右表）· {Order.Code}（{Order.CustomerName}）";
    public string DeliveredByDisplay => !string.IsNullOrWhiteSpace(Order.DeliveredBy)
        ? Order.DeliveredBy
        : (!string.IsNullOrWhiteSpace(Order.CreatorName) ? Order.CreatorName : "-");
    public bool CanModifyLines => !Order.InventoryDeducted;
    public bool CanReject => string.Equals(Order.FinanceStatus, "pending_review", StringComparison.Ordinal)
                             && !string.Equals(Order.ArStatus, "posted", StringComparison.Ordinal)
                             && !IsSubmitting && !IsRejecting;
    public bool HasDeliveryMark => Order.DeliveryHasMark;
    public bool HasDeliveryChangedOnly => !Order.DeliveryHasMark && Order.DeliveryChanged;
    public bool IsDeliveryConsistent => !Order.DeliveryHasMark && !Order.DeliveryChanged;
    public bool HasDeliveryRemark => !string.IsNullOrWhiteSpace(Order.DeliveryRemark);
    public bool HasRemovedSnapshots => RemovedSnapshots.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsReceivableType => OutboundDomainHelper.IsReceivableType(SelectedType);
    public string PartnerDefaultTaxMode => TaxModes.NormalizePartnerDefault(Order.PartnerDefaultTaxMode);
    public string PartnerTaxBadgeText => TaxModes.PartnerLabel(PartnerDefaultTaxMode);
    public bool NeedsExplicitTaxConfirm => IsReceivableType && TaxModes.PartnerRequiresExplicitConfirm(PartnerDefaultTaxMode);
    public bool ShowTaxUnselectedBanner => NeedsExplicitTaxConfirm && !TaxModes.IsExplicitDocumentMode(HeaderTaxMode);
    public string TaxUnselectedBannerText => string.Equals(PartnerDefaultTaxMode, TaxModes.Unset, StringComparison.Ordinal)
        ? "该客户尚未设置默认计税方式，请先选择本单「含税」或「未税」（审核确认时可一键补全档案）。"
        : "该客户为「混合（按单确认）」，请先明确选择本单「含税」或「未税」。";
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
    public bool IsBusy => IsLoading || IsSubmitting || IsRejecting;

    public decimal CarrierCost => ParseNonNegative(CarrierCostText);
    public decimal OtherCost => ParseNonNegative(OtherCostText);
    public decimal TotalMaterialAmount => Lines.Sum(l => l.LineAmount);
    public decimal TotalOrderAmount => TotalMaterialAmount + CarrierCost + OtherCost;
    public decimal TaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public int UnpricedCount => Lines.Count(l => l.Price <= 0m);

    public string TotalOrderAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalOrderAmount)}";
    public string TaxableAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TaxableAmount)}";
    public string ArPostBadgeText
    {
        get
        {
            if (!IsReceivableType) return "赠品不计应收";
            if (UnpricedCount > 0) return $"含 {UnpricedCount} 项未定价（审核后应收暂挂 pending）";
            return "全部定价，审核即记应收";
        }
    }
    public string AnnexHeaderText => $"签字回单原图（{AnnexList.Count} 张）";

    public event Action? CompletedSucceeded;
    public event Action<int>? AnnexListChanged;

    public OutboundFinanceApproveViewModel(IWmsApiClient apiClient, IDialogService dialogs, OutboundOrderItem order, bool canEditCustomer = false)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _canEditCustomer = canEditCustomer;
        Order = order;

        _selectedType = string.IsNullOrWhiteSpace(order.Type) ? OutboundTypes.Sale : order.Type;
        var isPendingReview = string.Equals(order.FinanceStatus, "pending_review", StringComparison.Ordinal);
        var partnerTax = TaxModes.NormalizePartnerDefault(order.PartnerDefaultTaxMode);
        if (isPendingReview)
        {
            if (partnerTax is TaxModes.Included or TaxModes.Excluded)
            {
                _headerTaxMode = partnerTax;
            }
            else if (string.IsNullOrWhiteSpace(order.PartnerDefaultTaxMode) && TaxModes.IsExplicitDocumentMode(order.TaxMode))
            {
                // 兼容旧单测/旧服务端未下发 partner_default_tax_mode 字段时保留单据显式计税
                _headerTaxMode = order.TaxMode.Trim();
            }
            else
            {
                _headerTaxMode = string.Empty;
            }
        }
        else if (TaxModes.IsExplicitDocumentMode(order.TaxMode))
        {
            _headerTaxMode = order.TaxMode.Trim();
        }
        else if (partnerTax is TaxModes.Included or TaxModes.Excluded)
        {
            _headerTaxMode = partnerTax;
        }
        else
        {
            _headerTaxMode = string.Empty;
        }
        _receiptDate = order.ReceiptTime > 0 ? BeijingTime.FromUnix(order.ReceiptTime).Date : BeijingTime.Today;
        _carrierCostText = order.CarrierCost.ToString("0.###", CultureInfo.InvariantCulture);
        _otherCostText = order.OtherCost.ToString("0.###", CultureInfo.InvariantCulture);
        _remark = order.Remark ?? string.Empty;

        if (order.Annex is { Count: > 0 })
        {
            foreach (var key in order.Annex.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                _originalAnnexSet.Add(key);
                AnnexList.Add(key);
            }
        }
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            var entitiesTask = LoadOperatingEntitiesAsync();
            var materialsTask = _apiClient.GetOutboundMaterialsAsync(Order.Code);
            await Task.WhenAll(entitiesTask, materialsTask);

            var materials = await materialsTask;
            var plannedMap = (Order.DispatchMaterials ?? [])
                .GroupBy(d => d.MaterialId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First().Quantity, StringComparer.Ordinal);
            var hasSnapshot = (Order.DispatchMaterials?.Count ?? 0) > 0;

            var isPendingReview = string.Equals(Order.FinanceStatus, "pending_review", StringComparison.Ordinal);
            var isStaleDraftTax = isPendingReview
                && !string.IsNullOrWhiteSpace(Order.PartnerDefaultTaxMode)
                && (NeedsExplicitTaxConfirm || !string.Equals(Order.TaxMode?.Trim(), HeaderTaxMode, StringComparison.Ordinal));
            Lines.Clear();
            foreach (var m in materials)
            {
                decimal? plannedQty = hasSnapshot
                    ? (plannedMap.TryGetValue(m.MaterialId, out var q) ? q : null)
                    : m.Quantity;
                var lineTaxIncluded = isStaleDraftTax
                    ? IsHeaderTaxIncluded
                    : (string.Equals(m.TaxMode, TaxModes.Excluded, StringComparison.Ordinal)
                        ? false
                        : (string.Equals(m.TaxMode, TaxModes.Included, StringComparison.Ordinal) ? true : IsHeaderTaxIncluded));

                Lines.Add(new FinanceApproveLineVm(
                    m.MaterialId,
                    m.Name,
                    m.Model,
                    m.Specification,
                    m.Unit,
                    plannedQty,
                    m.Quantity,
                    m.Price,
                    lineTaxIncluded,
                    CanModifyLines,
                    () => IsReceivableType,
                    RecalculateSummary));
            }

            RebuildRemovedSnapshots();
            await FetchLatestPricesAsync(Lines.Select(l => l.MaterialId).ToList(), fillZeroLines: false);
            RecalculateSummary();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载出库明细失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadOperatingEntitiesAsync()
    {
        try
        {
            var opts = await _apiClient.GetOperatingEntityOptionsAsync("all");
            OperatingEntityOptions.Clear();
            OperatingEntityOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "默认继承开单主体", ShortName = "默认继承开单主体" });
            foreach (var opt in opts)
            {
                OperatingEntityOptions.Add(opt);
            }

            if (!string.IsNullOrWhiteSpace(Order.OperatingEntityId))
            {
                var found = OperatingEntityOptions.FirstOrDefault(x => string.Equals(x.Id, Order.OperatingEntityId, StringComparison.Ordinal));
                if (found is null)
                {
                    found = new OperatingEntityOption
                    {
                        Id = Order.OperatingEntityId,
                        Name = string.IsNullOrWhiteSpace(Order.OperatingEntityName) ? Order.OperatingEntityShortName : Order.OperatingEntityName,
                        ShortName = Order.OperatingEntityShortName
                    };
                    OperatingEntityOptions.Add(found);
                }
                SelectedOperatingEntity = found;
            }
            else
            {
                SelectedOperatingEntity = OperatingEntityOptions[0];
            }
        }
        catch
        {
            if (OperatingEntityOptions.Count == 0)
            {
                OperatingEntityOptions.Add(new OperatingEntityOption
                {
                    Id = Order.OperatingEntityId ?? string.Empty,
                    Name = string.IsNullOrWhiteSpace(Order.OperatingEntityDisplayName) ? "默认继承开单主体" : Order.OperatingEntityDisplayName,
                    ShortName = Order.OperatingEntityDisplayName
                });
                SelectedOperatingEntity = OperatingEntityOptions[0];
            }
        }
    }

    private async Task FetchLatestPricesAsync(IReadOnlyList<string> materialIds, bool fillZeroLines)
    {
        if (string.IsNullOrWhiteSpace(Order.CustomerId) || materialIds.Count == 0) return;
        try
        {
            var latest = await _apiClient.GetLatestMaterialPricesAsync(Order.CustomerId, materialIds);
            var map = latest.ToDictionary(x => x.MaterialId, StringComparer.Ordinal);
            foreach (var line in Lines)
            {
                if (map.TryGetValue(line.MaterialId, out var info))
                {
                    line.ApplyReferencePrice(info, fillZeroLines);
                }
            }
        }
        catch
        {
            // 参考价拉取失败不阻断人工核价
        }
    }

    public async Task<IReadOnlyList<PriceHistoryTagItem>> LoadLinePriceHistoryAsync(
        FinanceApproveLineVm? line,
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

    public void ApplyHistoricalPrice(FinanceApproveLineVm? line, PriceHistoryTagItem? tag)
    {
        if (IsBusy || line is null || tag is null) return;
        line.SetPrice(tag.Price);
    }

    public async Task<bool> DeleteHistoricalPriceAsync(FinanceApproveLineVm? line, PriceHistoryTagItem? tag)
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
            _ = FetchLatestPricesAsync([line.MaterialId], fillZeroLines: false);
            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"删除历史单价失败：{ApiErrorFormatter.Format(ex)}";
            return false;
        }
    }

    partial void OnSelectedTypeChanged(string value)
    {
        foreach (var line in Lines) line.NotifyTypeChanged();
        RecalculateSummary();
    }

    partial void OnHeaderTaxModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsHeaderTaxIncluded));
        OnPropertyChanged(nameof(IsHeaderTaxExcluded));
        OnPropertyChanged(nameof(HeaderTaxIncluded));
        OnPropertyChanged(nameof(ShowTaxUnselectedBanner));
        if (TaxModes.IsExplicitDocumentMode(value))
        {
            var included = string.Equals(value, TaxModes.Included, StringComparison.Ordinal);
            foreach (var line in Lines) line.TaxIncluded = included;
        }
        RecalculateSummary();
    }

    partial void OnCarrierCostTextChanged(string value) => RecalculateSummary();
    partial void OnOtherCostTextChanged(string value) => RecalculateSummary();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnIsSubmittingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanReject));
    }
    partial void OnIsRejectingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanReject));
    }

    private void RecalculateSummary()
    {
        OnPropertyChanged(nameof(IsReceivableType));
        OnPropertyChanged(nameof(TotalMaterialAmount));
        OnPropertyChanged(nameof(TotalOrderAmount));
        OnPropertyChanged(nameof(TaxableAmount));
        OnPropertyChanged(nameof(UnpricedCount));
        OnPropertyChanged(nameof(TotalOrderAmountText));
        OnPropertyChanged(nameof(TaxableAmountText));
        OnPropertyChanged(nameof(ArPostBadgeText));
    }

    private void RebuildRemovedSnapshots()
    {
        RemovedSnapshots.Clear();
        if (Order.DispatchMaterials is not { Count: > 0 })
        {
            OnPropertyChanged(nameof(HasRemovedSnapshots));
            return;
        }
        var currentIds = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        foreach (var snap in Order.DispatchMaterials)
        {
            if (!currentIds.Contains(snap.MaterialId))
            {
                RemovedSnapshots.Add(snap);
            }
        }
        OnPropertyChanged(nameof(HasRemovedSnapshots));
    }

    [RelayCommand]
    private async Task AddMaterialsAsync()
    {
        if (!CanModifyLines) return;
        var existing = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        var picked = _dialogs.PickMaterials(existing);
        if (picked is null || picked.Count == 0) return;

        var addedIds = new List<string>();
        foreach (var m in picked)
        {
            if (existing.Contains(m.Id)) continue;
            Lines.Add(new FinanceApproveLineVm(
                m.Id, m.Name, m.Model, m.Specification, m.Unit,
                plannedQuantity: null,
                initialQuantity: null,
                initialPrice: 0m,
                taxIncluded: HeaderTaxIncluded,
                canEditQuantity: true,
                isReceivableType: () => IsReceivableType,
                onChanged: RecalculateSummary));
            addedIds.Add(m.Id);
        }

        RebuildRemovedSnapshots();
        if (addedIds.Count > 0)
        {
            await FetchLatestPricesAsync(addedIds, fillZeroLines: false);
        }
        RecalculateSummary();
    }

    [RelayCommand]
    private void RemoveLine(FinanceApproveLineVm? line)
    {
        if (!CanModifyLines || line is null) return;
        Lines.Remove(line);
        RebuildRemovedSnapshots();
        RecalculateSummary();
    }

    [RelayCommand]
    public async Task UploadAnnexPhotosAsync()
    {
        if (IsUploading) return;
        var files = _dialogs.PickImageFiles("财务补充签字回单照片（支持多选）");
        if (files is null || files.Count == 0) return;

        IsUploading = true;
        ErrorMessage = string.Empty;
        try
        {
            var lastIndex = AnnexList.Count - 1;
            foreach (var f in files)
            {
                if (AnnexList.Count >= 10)
                {
                    _dialogs.ShowWarning("回单照片数量上限", "单张出库单最多保留 10 张签收回单照片。");
                    break;
                }
                var url = await _apiClient.UploadScopedImageAsync(f, ClientConstants.OutboundReceiptImageScope);
                if (!AnnexList.Contains(url, StringComparer.Ordinal))
                {
                    AnnexList.Add(url);
                    lastIndex = AnnexList.Count - 1;
                }
            }
            OnPropertyChanged(nameof(AnnexHeaderText));
            AnnexListChanged?.Invoke(Math.Max(0, lastIndex));
        }
        catch (Exception ex)
        {
            ErrorMessage = $"上传回单照片失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsUploading = false;
        }
    }

    [RelayCommand]
    private void RemoveCurrentAnnex(int currentIndex)
    {
        if (currentIndex < 0 || currentIndex >= AnnexList.Count) return;
        var key = AnnexList[currentIndex];
        if (_originalAnnexSet.Contains(key))
        {
            _dialogs.ShowWarning("原始回单受保护", "原签收回单照片由系统归档保留不可删除，仅支持移除本次核价期间新补充上传的照片。");
            return;
        }
        if (!_dialogs.Confirm("移除补充照片", "确认移除本次核价期间新上传的回单照片吗？", warning: true))
        {
            return;
        }
        AnnexList.RemoveAt(currentIndex);
        OnPropertyChanged(nameof(AnnexHeaderText));
        var nextIdx = AnnexList.Count == 0 ? 0 : Math.Min(currentIndex, AnnexList.Count - 1);
        AnnexListChanged?.Invoke(nextIdx);
    }

    [RelayCommand]
    public async Task ApproveAsync()
    {
        if (IsSubmitting || IsRejecting) return;
        ErrorMessage = string.Empty;

        if (Lines.Count == 0)
        {
            ErrorMessage = "物料明细不能为空。";
            return;
        }

        for (var i = 0; i < Lines.Count; i++)
        {
            var line = Lines[i];
            if (line.HasInvalidQuantity)
            {
                ErrorMessage = $"第 {i + 1} 行「{line.Name}」的实交数量格式无效（仅支持非负数字）。";
                return;
            }
            if (line.Quantity is null || line.Quantity <= 0m)
            {
                ErrorMessage = line.Quantity is null
                    ? $"请填写第 {i + 1} 行「{line.Name}」的实交数量。"
                    : $"第 {i + 1} 行「{line.Name}」实交数量必须大于 0。";
                return;
            }
            if (line.HasInvalidPrice)
            {
                ErrorMessage = $"第 {i + 1} 行「{line.Name}」的单价格式无效（仅支持非负数字）。";
                return;
            }
            if (line.Price < 0m)
            {
                ErrorMessage = $"第 {i + 1} 行「{line.Name}」单价不能小于 0。";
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

        var effectiveHeaderTax = TaxModes.IsExplicitDocumentMode(HeaderTaxMode)
            ? HeaderTaxMode
            : (!IsReceivableType ? TaxModes.Included : string.Empty);
        if (string.IsNullOrEmpty(effectiveHeaderTax))
        {
            ErrorMessage = "该客户尚未设置明确默认计税方式（或为混合计税），请先选择本单「含税」或「未税」。";
            return;
        }

        var unpricedTip = IsReceivableType && UnpricedCount > 0
            ? $"注意：当前含 {UnpricedCount} 项 0 元未定价物料，审核通过后应收将暂挂（pending），待走完报价流程后再补价记应收。"
            : string.Empty;

        string? savePartnerDefaultMode = null;
        if (NeedsExplicitTaxConfirm && !string.IsNullOrWhiteSpace(Order.PartnerDefaultTaxMode))
        {
            var includedLines = Lines.Where(l => l.TaxIncluded).ToList();
            var excludedLines = Lines.Where(l => !l.TaxIncluded).ToList();
            var taxConfirm = _dialogs.ShowTaxConfirmDialog(new TaxConfirmRequest(
                PartnerKindLabel: "客户",
                PartnerName: Order.CustomerName,
                PartnerDefaultTaxMode: PartnerDefaultTaxMode,
                HeaderTaxMode: effectiveHeaderTax,
                IncludedLineCount: includedLines.Count,
                ExcludedLineCount: excludedLines.Count,
                IncludedAmount: includedLines.Sum(l => l.LineAmount),
                ExcludedAmount: excludedLines.Sum(l => l.LineAmount),
                CanSavePartnerDefault: _canEditCustomer,
                ExtraWarning: string.IsNullOrEmpty(unpricedTip) ? null : unpricedTip,
                ConfirmButtonText: "确认入账"));
            if (!taxConfirm.Confirmed)
            {
                return;
            }
            savePartnerDefaultMode = taxConfirm.SavePartnerDefaultMode;
        }
        else
        {
            var confirmMsg = $"确认核价审核通过？\r\n单号：{Order.Code}\r\n客户：{Order.CustomerName}\r\n合计金额：{TotalOrderAmountText}（开票池：{TaxableAmountText}）{(string.IsNullOrEmpty(unpricedTip) ? string.Empty : "\r\n" + unpricedTip)}";
            if (!_dialogs.Confirm("财务核价入账确认", confirmMsg, warning: IsReceivableType && UnpricedCount > 0))
            {
                return;
            }
        }

        long? receiptUnix = null;
        if (ReceiptDate.HasValue)
        {
            var ymd = BeijingTime.FormatDate(ReceiptDate.Value);
            receiptUnix = Order.ReceiptTime > 0 && string.Equals(BeijingTime.FormatDate(Order.ReceiptTime), ymd, StringComparison.Ordinal)
                ? Order.ReceiptTime
                : BeijingTime.StartOfDayUnix(ReceiptDate.Value);
        }

        var req = new OutboundFinanceApproveRequest
        {
            Code = Order.Code,
            RevisionNo = Order.RevisionNo,
            Type = SelectedType,
            OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
            TaxMode = effectiveHeaderTax,
            ReceiptTime = receiptUnix,
            CarrierCost = carrierCost,
            OtherCost = otherCost,
            Annex = AnnexList.ToList(),
            Remark = Remark?.Trim() ?? string.Empty,
            Materials = Lines.Select(l => new OutboundCorrectMaterial
            {
                MaterialId = l.MaterialId,
                Quantity = l.Quantity!.Value,
                Price = l.Price,
                TaxMode = l.TaxIncluded ? TaxModes.Included : TaxModes.Excluded
            }).ToList()
        };

        IsSubmitting = true;
        try
        {
            await _apiClient.FinanceApproveOutboundAsync(req);
            if (!string.IsNullOrWhiteSpace(savePartnerDefaultMode))
            {
                await PartnerTaxHelper.TrySavePartnerDefaultTaxModeAsync(
                    _apiClient,
                    _dialogs,
                    isCustomer: true,
                    Order.CustomerId,
                    Order.CustomerName,
                    savePartnerDefaultMode);
            }
            CompletedSucceeded?.Invoke();
        }
        catch (ApiTransportException ex)
        {
            ErrorMessage = $"{ex.Message} 请先刷新出库列表核对审核状态，切勿盲目重复提交。";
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
    public async Task RejectAsync()
    {
        if (!CanReject) return;
        var reason = _dialogs.PromptText(
            "退回重签",
            "请输入退回重签原因（将展示给发货人员，单据将退回【已出库·待签收】状态）：",
            placeholder: "例如：签字回单照片模糊、漏拍涂改页",
            confirmButtonText: "确认退回",
            required: true,
            requiredMessage: "退回原因不能为空");
        if (string.IsNullOrWhiteSpace(reason)) return;

        IsRejecting = true;
        ErrorMessage = string.Empty;
        try
        {
            await _apiClient.FinanceRejectOutboundAsync(new OutboundFinanceRejectRequest
            {
                Code = Order.Code,
                RevisionNo = Order.RevisionNo,
                Reason = reason.Trim()
            });
            CompletedSucceeded?.Invoke();
        }
        catch (ApiTransportException ex)
        {
            ErrorMessage = $"{ex.Message} 请先刷新列表核对退回状态。";
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsRejecting = false;
        }
    }

    private static decimal ParseNonNegative(string? text)
        => TryParseNonNegative(text, out var v) ? v : 0m;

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
