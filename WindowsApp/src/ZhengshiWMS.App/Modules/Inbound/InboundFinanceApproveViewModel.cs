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

namespace ZhengshiWMS.App.Modules.Inbound;

public sealed partial class InboundFinanceApproveLineVm : ObservableObject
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
    [ObservableProperty] private InboundLatestPriceItem? _refPrice;
    [ObservableProperty] private bool _autoFilled;

    public bool HasInvalidQuantity { get; private set; }
    public bool HasInvalidPrice { get; private set; }
    public string TitleDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SubDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";
    public decimal LineAmount => (Quantity ?? 0m) * Price;
    public string SubtotalText => $"¥{OutboundDomainHelper.FormatMoney3(LineAmount)}";
    public bool IsUnpriced => Price <= 0m;

    public string AvgQuantityHintText => RefPrice is { AvgQuantity: > 0m }
        ? $"均量 {OutboundDomainHelper.FormatQty(RefPrice.AvgQuantity)}"
        : string.Empty;
    public bool HasAvgQuantityHint => !string.IsNullOrEmpty(AvgQuantityHintText);

    public string ReferenceHintText => RefPrice is { Price: > 0m }
        ? $"历史参考 ¥{OutboundDomainHelper.FormatMoney3(RefPrice.Price)} ({BeijingTime.FormatDate(RefPrice.LastDate)})"
        : "暂无往来历史价";

    public InboundFinanceApproveLineVm(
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

    public void ApplyReferencePrice(InboundLatestPriceItem info)
    {
        RefPrice = info;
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
        OnPropertyChanged(nameof(IsUnpriced));
        OnPropertyChanged(nameof(AvgQuantityHintText));
        OnPropertyChanged(nameof(HasAvgQuantityHint));
        OnPropertyChanged(nameof(ReferenceHintText));
    }
}

/// <summary>
/// 入库财务左图右表核价入账与退回待改 ViewModel（1:1 对齐 web/src/views/inbound/receipt/components/FinanceApprove.vue）。
/// </summary>
public sealed partial class InboundFinanceApproveViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly bool _canEditSupplier;
    private readonly bool _canEditCustomer;
    private readonly HashSet<string> _originalAnnexSet = new(StringComparer.Ordinal);

    public InboundReceiptItem Receipt { get; }
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<CarrierItem> Carriers { get; } = [];
    public ObservableCollection<InboundFinanceApproveLineVm> Lines { get; } = [];
    public ObservableCollection<string> AnnexList { get; } = [];

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private bool _isRejecting;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private DateTime? _receivingDate;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private CarrierItem? _selectedCarrier;
    [ObservableProperty] private string _headerTaxMode = string.Empty;
    [ObservableProperty] private string _carrierCostText;
    [ObservableProperty] private string _otherCostText;
    [ObservableProperty] private string _remark;
    [ObservableProperty] private string _errorMessage = string.Empty;

    private bool _initializing;

    public bool IsReturn => InboundDomainHelper.IsReturnType(Receipt.Type);
    public string WindowTitle => $"财务核价入账（左图右表）· {Receipt.Code}（{Receipt.PartnerDisplayName}）";
    public string PartnerRoleLabel => IsReturn ? "退货客户：" : "供应商：";
    public string PartnerDefaultTaxMode => TaxModes.NormalizePartnerDefault(Receipt.PartnerDefaultTaxMode);
    public string PartnerTaxBadgeText => TaxModes.PartnerLabel(PartnerDefaultTaxMode);
    public bool NeedsExplicitTaxConfirm => TaxModes.PartnerRequiresExplicitConfirm(PartnerDefaultTaxMode);
    public bool ShowTaxUnselectedBanner => NeedsExplicitTaxConfirm && !TaxModes.IsExplicitDocumentMode(HeaderTaxMode);
    public string TaxUnselectedBannerText => string.Equals(PartnerDefaultTaxMode, TaxModes.Unset, StringComparison.Ordinal)
        ? $"该{(IsReturn ? "退货客户" : "供应商")}尚未设置默认计税方式，请先选择本单「含税」或「未税」（审核确认时可一键补全档案）。"
        : $"该{(IsReturn ? "退货客户" : "供应商")}为「混合（按单确认）」，请先明确选择本单「含税」或「未税」。";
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
    public string CreatorDisplay => string.IsNullOrWhiteSpace(Receipt.CreatorName) ? "—" : Receipt.CreatorName;
    public string InfoBannerText => IsReturn
        ? "核价通过且全部定价后，将自动生成客户「退货冲减」流水冲减客户应收余额。"
        : "核价通过且全部定价后，将按物料总金额自动生成供应商「采购应付」流水（不含运费/杂费）；实际付款请在供应商往来流水中手工登记。";
    public string AmountLabel => IsReturn ? "退货冲减总额：" : "采购应付总额：";
    public string ApproveButtonText => IsReturn ? "核价通过并冲减应收" : "核价通过并记入应付";
    public string AnnexHeaderText => $"送货单 / 回单附件（{AnnexList.Count} 张）";

    public decimal TotalMaterialAmount => Lines.Sum(l => l.LineAmount);
    public decimal TotalTaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public int UnpricedCount => Lines.Count(l => l.Price <= 0m);
    public bool HasUnpriced => UnpricedCount > 0;
    public string UnpricedBadgeText => $"{UnpricedCount} 项未定价";
    public string TotalMaterialAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalMaterialAmount)}";
    public string TotalTaxableAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalTaxableAmount)}";

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsBusy => IsLoading || IsSubmitting || IsRejecting;
    public bool CanReject => !IsSubmitting && !IsRejecting;

    public event Action? CompletedSucceeded;
    public event Action<int>? AnnexListChanged;

    public InboundFinanceApproveViewModel(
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

        var isPendingReview = string.Equals(receipt.FinanceStatus, "pending_review", StringComparison.Ordinal);
        var partnerTax = TaxModes.NormalizePartnerDefault(receipt.PartnerDefaultTaxMode);
        if (isPendingReview)
        {
            if (partnerTax is TaxModes.Included or TaxModes.Excluded)
            {
                _headerTaxMode = partnerTax;
            }
            else if (string.IsNullOrWhiteSpace(receipt.PartnerDefaultTaxMode) && TaxModes.IsExplicitDocumentMode(receipt.TaxMode))
            {
                _headerTaxMode = receipt.TaxMode.Trim();
            }
            else
            {
                _headerTaxMode = string.Empty;
            }
        }
        else if (TaxModes.IsExplicitDocumentMode(receipt.TaxMode))
        {
            _headerTaxMode = receipt.TaxMode.Trim();
        }
        else if (partnerTax is TaxModes.Included or TaxModes.Excluded)
        {
            _headerTaxMode = partnerTax;
        }
        else
        {
            _headerTaxMode = string.Empty;
        }
        _receivingDate = receipt.ReceivingDate > 0 ? BeijingTime.FromUnix(receipt.ReceivingDate).Date : BeijingTime.Today;
        _carrierCostText = receipt.CarrierCost.ToString("0.###", CultureInfo.InvariantCulture);
        _otherCostText = receipt.OtherCost.ToString("0.###", CultureInfo.InvariantCulture);
        _remark = receipt.Remark ?? string.Empty;

        if (receipt.Annex is { Count: > 0 })
        {
            foreach (var key in receipt.Annex.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                _originalAnnexSet.Add(key);
                AnnexList.Add(key);
            }
        }
    }

    public async Task InitializeAsync()
    {
        _initializing = true;
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            var entTask = LoadOperatingEntitiesAsync();
            var carTask = LoadCarriersAsync();

            var isPendingReview = string.Equals(Receipt.FinanceStatus, "pending_review", StringComparison.Ordinal);
            var isStaleDraftTax = isPendingReview
                && !string.IsNullOrWhiteSpace(Receipt.PartnerDefaultTaxMode)
                && (NeedsExplicitTaxConfirm || !string.Equals(Receipt.TaxMode?.Trim(), HeaderTaxMode, StringComparison.Ordinal));
            Lines.Clear();
            foreach (var m in InboundDomainHelper.SortedMaterials(Receipt))
            {
                var qty = m.EffectiveQuantity;
                var lineTax = isStaleDraftTax
                    ? IsHeaderTaxIncluded
                    : (string.Equals(m.TaxMode, TaxModes.Excluded, StringComparison.Ordinal)
                        ? false
                        : (string.Equals(m.TaxMode, TaxModes.Included, StringComparison.Ordinal) ? true : IsHeaderTaxIncluded));

                Lines.Add(new InboundFinanceApproveLineVm(
                    m.Id, m.Name, m.Model, m.Specification, m.Unit,
                    qty > 0m ? qty : null,
                    m.Price,
                    lineTax,
                    RecalculateSummary));
            }

            await Task.WhenAll(entTask, carTask, FetchReferencePricesAsync(Lines.Select(l => l.MaterialId).ToList()));
            RecalculateSummary();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"初始化核价台失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            _initializing = false;
            IsLoading = false;
        }
    }

    private async Task LoadOperatingEntitiesAsync()
    {
        try
        {
            var opts = await _apiClient.GetOperatingEntityOptionsAsync("all");
            OperatingEntities.Clear();
            OperatingEntities.Add(new OperatingEntityOption { Id = string.Empty, Name = "默认继承入库主体", ShortName = "默认继承入库主体" });
            foreach (var e in opts) OperatingEntities.Add(e);

            if (!string.IsNullOrWhiteSpace(Receipt.OperatingEntityId))
            {
                var found = OperatingEntities.FirstOrDefault(x => string.Equals(x.Id, Receipt.OperatingEntityId, StringComparison.Ordinal));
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
        }
        catch
        {
            if (OperatingEntities.Count == 0)
            {
                OperatingEntities.Add(new OperatingEntityOption
                {
                    Id = Receipt.OperatingEntityId ?? string.Empty,
                    Name = Receipt.OperatingEntityDisplayName,
                    ShortName = Receipt.OperatingEntityDisplayName
                });
                SelectedOperatingEntity = OperatingEntities[0];
            }
        }
    }

    private async Task LoadCarriersAsync()
    {
        try
        {
            var page = await _apiClient.GetCarriersAsync(1, 100);
            Carriers.Clear();
            Carriers.Add(new CarrierItem { Id = string.Empty, Name = "无承运商" });
            foreach (var c in page.List) Carriers.Add(c);

            if (!string.IsNullOrWhiteSpace(Receipt.CarrierId))
            {
                var found = Carriers.FirstOrDefault(x => string.Equals(x.Id, Receipt.CarrierId, StringComparison.Ordinal));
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
        catch
        {
            if (Carriers.Count == 0)
            {
                Carriers.Add(new CarrierItem { Id = string.Empty, Name = "无承运商" });
                SelectedCarrier = Carriers[0];
            }
        }
    }

    private async Task FetchReferencePricesAsync(IReadOnlyList<string> materialIds)
    {
        if (materialIds.Count == 0) return;
        var hasPartner = IsReturn ? !string.IsNullOrWhiteSpace(Receipt.CustomerId) : !string.IsNullOrWhiteSpace(Receipt.SupplierId);
        if (!hasPartner) return;

        try
        {
            var refs = await _apiClient.GetInboundLatestPricesAsync(new InboundLatestPricesRequest
            {
                Type = Receipt.Type,
                SupplierId = IsReturn ? null : Receipt.SupplierId,
                CustomerId = IsReturn ? Receipt.CustomerId : null,
                MaterialIds = materialIds.ToList()
            });
            var map = refs.ToDictionary(x => x.MaterialId, StringComparer.Ordinal);
            foreach (var line in Lines)
            {
                if (map.TryGetValue(line.MaterialId, out var info))
                {
                    line.ApplyReferencePrice(info);
                }
            }
        }
        catch
        {
            // 参考价拉取失败不阻断核价
        }
    }

    public async Task<IReadOnlyList<PriceHistoryTagItem>> LoadLinePriceHistoryAsync(
        InboundFinanceApproveLineVm? line,
        CancellationToken ct = default)
    {
        if (line is null)
        {
            return [];
        }
        var hasPartner = IsReturn ? !string.IsNullOrWhiteSpace(Receipt.CustomerId) : !string.IsNullOrWhiteSpace(Receipt.SupplierId);
        if (!hasPartner)
        {
            return [];
        }
        var list = await _apiClient.GetInboundPriceHistoryAsync(
            Receipt.Type,
            line.MaterialId,
            IsReturn ? null : Receipt.SupplierId,
            IsReturn ? Receipt.CustomerId : null,
            ct);
        return list.Select(PriceHistoryTagItem.FromInboundPrice).ToList();
    }

    public void ApplyHistoricalPrice(InboundFinanceApproveLineVm? line, PriceHistoryTagItem? tag)
    {
        if (IsBusy || line is null || tag is null) return;
        line.SetPrice(tag.Price);
    }

    public async Task<bool> DeleteHistoricalPriceAsync(InboundFinanceApproveLineVm? line, PriceHistoryTagItem? tag)
    {
        if (IsBusy || line is null || tag is null || !tag.CanDelete || !IsReturn)
        {
            return false;
        }
        var customerId = !string.IsNullOrWhiteSpace(tag.PartnerId)
            ? tag.PartnerId
            : (Receipt.CustomerId ?? string.Empty);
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
            _ = FetchReferencePricesAsync([line.MaterialId]);
            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"删除历史单价失败：{ApiErrorFormatter.Format(ex)}";
            return false;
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
        RecalculateSummary();
    }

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
        OnPropertyChanged(nameof(TotalMaterialAmount));
        OnPropertyChanged(nameof(TotalTaxableAmount));
        OnPropertyChanged(nameof(UnpricedCount));
        OnPropertyChanged(nameof(HasUnpriced));
        OnPropertyChanged(nameof(UnpricedBadgeText));
        OnPropertyChanged(nameof(TotalMaterialAmountText));
        OnPropertyChanged(nameof(TotalTaxableAmountText));
    }

    [RelayCommand]
    private async Task AddMaterialsAsync()
    {
        var existing = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        var picked = _dialogs.PickMaterials(existing);
        if (picked is null || picked.Count == 0) return;

        var addedIds = new List<string>();
        foreach (var m in picked)
        {
            if (existing.Contains(m.Id)) continue;
            Lines.Add(new InboundFinanceApproveLineVm(
                m.Id, m.Name, m.Model, m.Specification, m.Unit,
                quantity: null,
                price: 0m,
                taxIncluded: HeaderTaxIncluded,
                onChanged: RecalculateSummary));
            addedIds.Add(m.Id);
        }

        if (addedIds.Count > 0)
        {
            await FetchReferencePricesAsync(addedIds);
        }
        RecalculateSummary();
    }

    [RelayCommand]
    private void RemoveLine(InboundFinanceApproveLineVm? line)
    {
        if (line is null) return;
        Lines.Remove(line);
        RecalculateSummary();
    }

    [RelayCommand]
    public async Task UploadAnnexPhotosAsync()
    {
        if (IsUploading) return;
        var files = _dialogs.PickImageFiles("财务补充送货单/退货单照片（支持多选）");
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
                    _dialogs.ShowWarning("附件照片数量上限", "单张入库单最多保留 10 张单据照片。");
                    break;
                }
                var url = await _apiClient.UploadScopedImageAsync(f, ClientConstants.InboundReceiptImageScope);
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
            ErrorMessage = $"上传照片失败：{ApiErrorFormatter.Format(ex)}";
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
            _dialogs.ShowWarning("原始附件受保护", "原入库单据照片由系统归档保留不可删除，仅支持移除本次核价期间新补充上传的照片。");
            return;
        }
        if (!_dialogs.Confirm("移除补充照片", "确认移除本次核价期间新上传的单据照片吗？", warning: true))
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
                ErrorMessage = $"第 {i + 1} 行「{line.Name}」的实收数量格式无效（仅支持非负数字）。";
                return;
            }
            if (line.Quantity is null || line.Quantity <= 0m)
            {
                ErrorMessage = line.Quantity is null
                    ? $"请填写第 {i + 1} 行「{line.Name}」的实收数量。"
                    : $"第 {i + 1} 行「{line.Name}」实收数量必须大于 0。";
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

        if (!TaxModes.IsExplicitDocumentMode(HeaderTaxMode))
        {
            ErrorMessage = $"该{(IsReturn ? "退货客户" : "供应商")}尚未设置明确默认计税方式（或为混合计税），请先选择本单「含税」或「未税」。";
            return;
        }

        var unpricedWarn = UnpricedCount > 0
            ? $"当前仍有 {UnpricedCount} 项物料单价为 0，审核通过后账务状态将暂挂「待入账」，待后续「调价」补齐全部单价后自动记入往来流水。"
            : null;

        string? savePartnerDefaultMode = null;
        if (NeedsExplicitTaxConfirm && !string.IsNullOrWhiteSpace(Receipt.PartnerDefaultTaxMode))
        {
            var includedLines = Lines.Where(l => l.TaxIncluded).ToList();
            var excludedLines = Lines.Where(l => !l.TaxIncluded).ToList();
            var taxConfirm = _dialogs.ShowTaxConfirmDialog(new TaxConfirmRequest(
                PartnerKindLabel: IsReturn ? "客户" : "供应商",
                PartnerName: Receipt.PartnerDisplayName,
                PartnerDefaultTaxMode: PartnerDefaultTaxMode,
                HeaderTaxMode: HeaderTaxMode,
                IncludedLineCount: includedLines.Count,
                ExcludedLineCount: excludedLines.Count,
                IncludedAmount: includedLines.Sum(l => l.LineAmount),
                ExcludedAmount: excludedLines.Sum(l => l.LineAmount),
                CanSavePartnerDefault: IsReturn ? _canEditCustomer : _canEditSupplier,
                ExtraWarning: unpricedWarn,
                ConfirmButtonText: ApproveButtonText));
            if (!taxConfirm.Confirmed) return;
            savePartnerDefaultMode = taxConfirm.SavePartnerDefaultMode;
        }
        else if (UnpricedCount > 0)
        {
            var ok = _dialogs.Confirm(
                "存在未定价物料",
                $"{unpricedWarn}\r\n\r\n确认继续通过吗？",
                warning: true);
            if (!ok) return;
        }

        IsSubmitting = true;
        try
        {
            await _apiClient.FinanceApproveInboundAsync(new InboundFinanceApproveRequest
            {
                Id = Receipt.Id,
                RevisionNo = Receipt.RevisionNo,
                Type = Receipt.Type,
                SupplierId = IsReturn ? null : Receipt.SupplierId,
                CustomerId = IsReturn ? Receipt.CustomerId : null,
                OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                TaxMode = HeaderTaxMode,
                ReceivingDate = ReceivingDate.HasValue ? BeijingTime.FormatDate(ReceivingDate.Value) : null,
                CarrierId = string.IsNullOrWhiteSpace(SelectedCarrier?.Id) ? null : SelectedCarrier.Id,
                CarrierCost = carrierCost,
                OtherCost = otherCost,
                Annex = AnnexList.ToList(),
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
                    IsReturn ? Receipt.CustomerId : Receipt.SupplierId,
                    Receipt.PartnerDisplayName,
                    savePartnerDefaultMode);
            }
            CompletedSucceeded?.Invoke();
        }
        catch (ApiTransportException ex)
        {
            ErrorMessage = $"{ex.Message} 请先刷新入库列表核对核价状态，切勿盲目重复提交。";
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
            "退回待修改",
            "请输入退回修改原因（将展示给仓管人员核改）：",
            placeholder: "例如：送货单照片不清晰 / 型号数量与纸单不符",
            confirmButtonText: "确认退回",
            required: true,
            requiredMessage: "退回原因不能为空");
        if (string.IsNullOrWhiteSpace(reason)) return;

        IsRejecting = true;
        ErrorMessage = string.Empty;
        try
        {
            await _apiClient.FinanceRejectInboundAsync(new InboundFinanceRejectRequest
            {
                Id = Receipt.Id,
                RevisionNo = Receipt.RevisionNo,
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
