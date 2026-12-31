using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

public sealed partial class FinanceApproveLineVm : ObservableObject
{
    private readonly Action _onChanged;
    private readonly Func<bool> _isReceivableType;
    private bool _syncing;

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

    public bool HasInvalidQuantity { get; private set; }
    public bool HasInvalidPrice { get; private set; }
    public bool IsAddedOnSite => PlannedQuantity is null;
    public string TitleDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SubDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";
    public decimal LineAmount => (Quantity ?? 0m) * Price;
    public string SubtotalText => $"¥{OutboundDomainHelper.FormatMoney3(LineAmount)}";
    public bool IsUnpricedWarning => _isReceivableType() && Price <= 0m;
    public bool HasRefPrice => RefPrice is { HasPrice: true, Price: > 0m };

    public string DiffHintText
    {
        get
        {
            if (PlannedQuantity is null) return "现场新增";
            if (Quantity is null || Math.Abs(PlannedQuantity.Value - Quantity.Value) > 0.000001m)
            {
                return $"原发 {OutboundDomainHelper.FormatQty(PlannedQuantity.Value)}";
            }
            return string.Empty;
        }
    }

    public bool HasDiffHint => !string.IsNullOrEmpty(DiffHintText);
    public bool IsQtyAnomaly => OutboundDomainHelper.IsQuantityAnomaly(Quantity, RefPrice);
    public string QtyAnomalyText => IsQtyAnomaly ? "超均量≥5倍" : string.Empty;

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
            return _isReceivableType() ? "暂无历史价（留空或 0 暂挂待报价）" : string.Empty;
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

    public void ApplyReferencePrice(MaterialLatestPriceItem info)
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
        if (string.IsNullOrEmpty(trimmed)) { HasInvalidQuantity = false; Quantity = null; }
        else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed) && parsed > 0m) { HasInvalidQuantity = false; Quantity = parsed; }
        else { HasInvalidQuantity = true; Quantity = null; }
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
        OnPropertyChanged(nameof(SubtotalText));
        OnPropertyChanged(nameof(IsUnpricedWarning));
        OnPropertyChanged(nameof(HasRefPrice));
        OnPropertyChanged(nameof(DiffHintText));
        OnPropertyChanged(nameof(HasDiffHint));
        OnPropertyChanged(nameof(IsQtyAnomaly));
        OnPropertyChanged(nameof(QtyAnomalyText));
        OnPropertyChanged(nameof(IsPriceDeviationWarning));
        OnPropertyChanged(nameof(PriceDeviationText));
        OnPropertyChanged(nameof(ReferenceHintText));
    }
}

public sealed partial class OutboundFinanceApproveViewModel : ObservableObject, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly IAttachmentFileService _attachmentService;
    private readonly ILinuxDialogService _dialogs;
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
    [ObservableProperty] private string _receiptDateText;
    [ObservableProperty] private string _headerTaxMode = string.Empty;
    [ObservableProperty] private string _carrierCostText;
    [ObservableProperty] private string _otherCostText;
    [ObservableProperty] private string _remark;
    [ObservableProperty] private string _errorMessage = string.Empty;

    [ObservableProperty] private int _currentAnnexIndex;
    [ObservableProperty] private Bitmap? _currentAnnexBitmap;
    [ObservableProperty] private string _annexStatusText = "暂无签收回单附件";
    [ObservableProperty] private double _imageZoom = 1.0;
    [ObservableProperty] private double _imageRotation;

    public string WindowTitle => $"财务左图右表核价入账 · {Order.Code}（{Order.CustomerName}）";
    public bool CanModifyLines => !Order.InventoryDeducted;
    public bool CanReject => string.Equals(Order.FinanceStatus, "pending_review", StringComparison.Ordinal)
                             && !string.Equals(Order.ArStatus, "posted", StringComparison.Ordinal)
                             && !IsSubmitting && !IsRejecting;
    public bool HasRemovedSnapshots => RemovedSnapshots.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsReceivableType => OutboundDomainHelper.IsReceivableType(SelectedType);
    public string PartnerDefaultTaxMode => TaxModes.NormalizePartnerDefault(Order.PartnerDefaultTaxMode);
    public string PartnerTaxBadgeText => $"客户档案：{TaxModes.PartnerFullLabel(PartnerDefaultTaxMode)}";
    public bool NeedsExplicitTaxConfirm => IsReceivableType && TaxModes.PartnerRequiresExplicitConfirm(PartnerDefaultTaxMode);
    public bool IsHeaderTaxIncluded => string.Equals(HeaderTaxMode, TaxModes.Included, StringComparison.Ordinal);
    public bool IsHeaderTaxExcluded => string.Equals(HeaderTaxMode, TaxModes.Excluded, StringComparison.Ordinal);
    public bool IsBusy => IsLoading || IsSubmitting || IsRejecting;

    public string DeliveryAlertText => Order.DeliveryHasMark
        ? $"【纸单有涂改】{Order.DeliveryRemark}"
        : (Order.DeliveryChanged ? $"【现场实交有调整】{Order.DeliveryRemark}" : "现场实交与原发清单一致");

    public decimal CarrierCost => ParseNonNegative(CarrierCostText);
    public decimal OtherCost => ParseNonNegative(OtherCostText);
    public decimal TotalMaterialAmount => Lines.Sum(l => l.LineAmount);
    public decimal TotalOrderAmount => TotalMaterialAmount + CarrierCost + OtherCost;
    public decimal TaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public int UnpricedCount => Lines.Count(l => l.Price <= 0m);

    public string TotalOrderAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalOrderAmount)}";
    public string TaxableAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TaxableAmount)}";
    public string ArPostBadgeText => !IsReceivableType
        ? "赠品不计应收"
        : (UnpricedCount > 0 ? $"含 {UnpricedCount} 项未定价（审核后应收暂挂 pending）" : "全部已定价，审核即记应收");

    public string AnnexHeaderText => AnnexList.Count > 0
        ? $"签字回单原图（第 {CurrentAnnexIndex + 1} / {AnnexList.Count} 张）"
        : "签字回单原图（0 张）";

    public event Action<bool>? RequestClose;

    public OutboundFinanceApproveViewModel(
        IWmsApiClient apiClient,
        IAttachmentFileService attachmentService,
        ILinuxDialogService dialogs,
        OutboundOrderItem order,
        bool canEditCustomer)
    {
        _apiClient = apiClient;
        _attachmentService = attachmentService;
        _dialogs = dialogs;
        _canEditCustomer = canEditCustomer;
        Order = order;

        _selectedType = string.IsNullOrWhiteSpace(order.Type) ? OutboundTypes.Sale : order.Type;
        var isPendingReview = string.Equals(order.FinanceStatus, "pending_review", StringComparison.Ordinal);
        var partnerTax = TaxModes.NormalizePartnerDefault(order.PartnerDefaultTaxMode);
        if (isPendingReview)
        {
            _headerTaxMode = partnerTax is TaxModes.Included or TaxModes.Excluded
                ? partnerTax
                : (string.IsNullOrWhiteSpace(order.PartnerDefaultTaxMode) && TaxModes.IsExplicitDocumentMode(order.TaxMode)
                    ? order.TaxMode.Trim()
                    : string.Empty);
        }
        else if (TaxModes.IsExplicitDocumentMode(order.TaxMode))
        {
            _headerTaxMode = order.TaxMode.Trim();
        }
        else
        {
            _headerTaxMode = partnerTax is TaxModes.Included or TaxModes.Excluded ? partnerTax : string.Empty;
        }

        _receiptDateText = order.ReceiptTime > 0 ? BeijingTime.FormatDate(order.ReceiptTime) : BeijingTime.FormatDate(BeijingTime.Today);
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

    partial void OnSelectedTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsReceivableType));
        OnPropertyChanged(nameof(NeedsExplicitTaxConfirm));
        foreach (var l in Lines) l.NotifyTypeChanged();
        RecalculateSummary();
    }

    partial void OnHeaderTaxModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsHeaderTaxIncluded));
        OnPropertyChanged(nameof(IsHeaderTaxExcluded));
        if (TaxModes.IsExplicitDocumentMode(value))
        {
            var inc = value == TaxModes.Included;
            foreach (var l in Lines) l.TaxIncluded = inc;
        }
        RecalculateSummary();
    }

    partial void OnCarrierCostTextChanged(string value) => RecalculateSummary();
    partial void OnOtherCostTextChanged(string value) => RecalculateSummary();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsBusy));
    partial void OnIsSubmittingChanged(bool value) { OnPropertyChanged(nameof(IsBusy)); OnPropertyChanged(nameof(CanReject)); }
    partial void OnIsRejectingChanged(bool value) { OnPropertyChanged(nameof(IsBusy)); OnPropertyChanged(nameof(CanReject)); }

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

            Lines.Clear();
            foreach (var m in materials)
            {
                decimal? plannedQty = hasSnapshot ? (plannedMap.TryGetValue(m.MaterialId, out var q) ? q : null) : m.Quantity;
                var lineTax = string.Equals(m.TaxMode, TaxModes.Excluded, StringComparison.Ordinal)
                    ? false
                    : (string.Equals(m.TaxMode, TaxModes.Included, StringComparison.Ordinal) ? true : IsHeaderTaxIncluded);

                Lines.Add(new FinanceApproveLineVm(
                    m.MaterialId, m.Name, m.Model, m.Specification, m.Unit,
                    plannedQty, m.Quantity, m.Price, lineTax, CanModifyLines,
                    () => IsReceivableType, RecalculateSummary));
            }

            RebuildRemovedSnapshots();
            await FetchLatestPricesAsync();
            RecalculateSummary();

            if (AnnexList.Count > 0)
            {
                await LoadAnnexPreviewAsync(0);
            }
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
            var list = await _apiClient.GetOperatingEntityOptionsAsync("all");
            OperatingEntityOptions.Clear();
            OperatingEntityOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "默认经营主体", ShortName = "默认经营主体" });
            foreach (var e in list) OperatingEntityOptions.Add(e);
            SelectedOperatingEntity = !string.IsNullOrWhiteSpace(Order.OperatingEntityId)
                ? OperatingEntityOptions.FirstOrDefault(x => x.Id == Order.OperatingEntityId) ?? OperatingEntityOptions[0]
                : OperatingEntityOptions[0];
        }
        catch { }
    }

    private async Task FetchLatestPricesAsync()
    {
        if (string.IsNullOrWhiteSpace(Order.CustomerId) || Lines.Count == 0) return;
        try
        {
            var ids = Lines.Select(l => l.MaterialId).Distinct().ToList();
            var latest = await _apiClient.GetLatestMaterialPricesAsync(Order.CustomerId, ids);
            var map = latest.GroupBy(x => x.MaterialId).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (var line in Lines)
            {
                if (map.TryGetValue(line.MaterialId, out var info))
                {
                    line.ApplyReferencePrice(info);
                }
            }
        }
        catch { }
    }

    private void RebuildRemovedSnapshots()
    {
        RemovedSnapshots.Clear();
        if (Order.DispatchMaterials is not { Count: > 0 }) return;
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

    private void RecalculateSummary()
    {
        OnPropertyChanged(nameof(TotalOrderAmountText));
        OnPropertyChanged(nameof(TaxableAmountText));
        OnPropertyChanged(nameof(ArPostBadgeText));
        OnPropertyChanged(nameof(UnpricedCount));
    }

    [RelayCommand]
    private void SelectTaxMode(string? mode)
    {
        if (TaxModes.IsExplicitDocumentMode(mode)) HeaderTaxMode = mode!;
    }

    [RelayCommand]
    private void ApplyReferencePrice(FinanceApproveLineVm? line)
    {
        if (line is not null && line.RefPrice is { HasPrice: true, Price: > 0m })
        {
            line.SetPrice(line.RefPrice.Price);
        }
    }

    [RelayCommand]
    private void ApplyAllReferencePrices()
    {
        foreach (var line in Lines)
        {
            if (line.Price <= 0m && line.RefPrice is { HasPrice: true, Price: > 0m })
            {
                line.SetPrice(line.RefPrice.Price);
            }
        }
    }

    [RelayCommand]
    private async Task AddMaterialsAsync()
    {
        if (!CanModifyLines || IsBusy) return;
        var existing = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        var picked = await _dialogs.PickMaterialsAsync(existing);
        if (picked is null || picked.Count == 0) return;

        foreach (var m in picked)
        {
            if (existing.Contains(m.Id)) continue;
            Lines.Add(new FinanceApproveLineVm(
                m.Id, m.Name, m.Model, m.Specification, m.Unit,
                plannedQuantity: null, initialQuantity: null, initialPrice: 0m,
                taxIncluded: !IsHeaderTaxExcluded, canEditQuantity: true,
                () => IsReceivableType, RecalculateSummary));
        }
        RebuildRemovedSnapshots();
        await FetchLatestPricesAsync();
        RecalculateSummary();
    }

    [RelayCommand]
    private void RemoveLine(FinanceApproveLineVm? line)
    {
        if (line is null || !CanModifyLines || IsBusy) return;
        Lines.Remove(line);
        RebuildRemovedSnapshots();
        RecalculateSummary();
    }

    // ─── 左侧回单图操作 ───

    private async Task LoadAnnexPreviewAsync(int index)
    {
        if (AnnexList.Count == 0)
        {
            var old = CurrentAnnexBitmap;
            CurrentAnnexBitmap = null;
            old?.Dispose();
            AnnexStatusText = "暂无签收回单附件，可点击「补传回单照片」上传。";
            OnPropertyChanged(nameof(AnnexHeaderText));
            return;
        }

        CurrentAnnexIndex = Math.Clamp(index, 0, AnnexList.Count - 1);
        ImageZoom = 1.0;
        ImageRotation = 0;
        OnPropertyChanged(nameof(AnnexHeaderText));
        AnnexStatusText = "正在加载回单原图……";

        try
        {
            var key = AnnexList[CurrentAnnexIndex];
            var local = await _attachmentService.DownloadToPreviewCacheAsync(key);
            if (_attachmentService.IsImageReference(key))
            {
                var old = CurrentAnnexBitmap;
                await using var fs = File.OpenRead(local);
                CurrentAnnexBitmap = new Bitmap(fs);
                old?.Dispose();
                AnnexStatusText = string.Empty;
            }
            else
            {
                var old = CurrentAnnexBitmap;
                CurrentAnnexBitmap = null;
                old?.Dispose();
                AnnexStatusText = $"非图片附件（{_attachmentService.ResolveFileName(key)}），点击「全屏查看」可使用系统程序打开。";
            }
        }
        catch (Exception ex)
        {
            AnnexStatusText = $"加载回单图失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    [RelayCommand]
    private Task PrevAnnexAsync() => AnnexList.Count > 1 ? LoadAnnexPreviewAsync((CurrentAnnexIndex - 1 + AnnexList.Count) % AnnexList.Count) : Task.CompletedTask;

    [RelayCommand]
    private Task NextAnnexAsync() => AnnexList.Count > 1 ? LoadAnnexPreviewAsync((CurrentAnnexIndex + 1) % AnnexList.Count) : Task.CompletedTask;

    [RelayCommand]
    private void ZoomIn() => ImageZoom = Math.Min(3.0, ImageZoom + 0.25);

    [RelayCommand]
    private void ZoomOut() => ImageZoom = Math.Max(0.5, ImageZoom - 0.25);

    [RelayCommand]
    private void RotateImage() => ImageRotation = (ImageRotation + 90) % 360;

    [RelayCommand]
    private Task OpenFullAnnexAsync()
        => AnnexList.Count == 0 ? Task.CompletedTask : _dialogs.ShowAttachmentsAsync($"签收回单 · {Order.Code}", AnnexList.ToList(), CurrentAnnexIndex);

    [RelayCommand]
    private async Task UploadSupplementalAnnexAsync()
    {
        if (IsUploading || IsBusy) return;
        var files = await _dialogs.PickImageFilesAsync("选择要补充上传的回单照片");
        if (files is null || files.Count == 0) return;

        IsUploading = true;
        ErrorMessage = string.Empty;
        try
        {
            var lastIdx = AnnexList.Count - 1;
            foreach (var f in files)
            {
                if (AnnexList.Count >= 10)
                {
                    await _dialogs.ShowWarningAsync("数量上限", "单张出库单最多保留 10 张回单照片。");
                    break;
                }
                var url = await _apiClient.UploadScopedImageAsync(f, ClientConstants.OutboundReceiptImageScope);
                if (!AnnexList.Contains(url, StringComparer.Ordinal))
                {
                    AnnexList.Add(url);
                    lastIdx = AnnexList.Count - 1;
                }
            }
            if (lastIdx >= 0) await LoadAnnexPreviewAsync(lastIdx);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"补传照片失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsUploading = false;
        }
    }

    [RelayCommand]
    private async Task RemoveCurrentAnnexAsync()
    {
        if (AnnexList.Count == 0) return;
        var key = AnnexList[CurrentAnnexIndex];
        if (_originalAnnexSet.Contains(key))
        {
            await _dialogs.ShowWarningAsync("原始回单受保护", "原签收回单照片由系统归档保留不可删除，仅支持移除本次核价期间新补充上传的照片。");
            return;
        }
        if (!await _dialogs.ConfirmAsync("移除补充照片", "确认移除本次核价期间补充上传的回单照片吗？", warning: true)) return;
        AnnexList.RemoveAt(CurrentAnnexIndex);
        await LoadAnnexPreviewAsync(Math.Max(0, CurrentAnnexIndex - 1));
    }

    [RelayCommand]
    public async Task ApproveAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;

        if (Lines.Count == 0) { ErrorMessage = "物料明细不能为空。"; return; }
        for (var i = 0; i < Lines.Count; i++)
        {
            var l = Lines[i];
            if (l.HasInvalidQuantity || l.Quantity is not > 0m)
            {
                ErrorMessage = $"请正确填写第 {i + 1} 行「{l.Name}」的大于 0 的实交数量。";
                return;
            }
            if (l.HasInvalidPrice || l.Price < 0m)
            {
                ErrorMessage = $"第 {i + 1} 行「{l.Name}」单价格式无效（仅支持非负数字）。";
                return;
            }
        }

        if (!TryParseNonNegative(CarrierCostText, out var carrierCost)) { ErrorMessage = "运费必须为非负数字。"; return; }
        if (!TryParseNonNegative(OtherCostText, out var otherCost)) { ErrorMessage = "其他费用必须为非负数字。"; return; }

        var effectiveTax = TaxModes.IsExplicitDocumentMode(HeaderTaxMode)
            ? HeaderTaxMode
            : (!IsReceivableType ? TaxModes.Included : string.Empty);
        if (string.IsNullOrEmpty(effectiveTax))
        {
            ErrorMessage = "请明确选择本单「含税」或「未税」。";
            return;
        }

        long? receiptUnix = null;
        if (!string.IsNullOrWhiteSpace(ReceiptDateText))
        {
            if (!BeijingTime.TryParseDate(ReceiptDateText.Trim(), out var rd))
            {
                ErrorMessage = "签收日期格式必须为 YYYY-MM-DD。";
                return;
            }
            var ymd = rd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            receiptUnix = Order.ReceiptTime > 0 && string.Equals(BeijingTime.FormatDate(Order.ReceiptTime), ymd, StringComparison.Ordinal)
                ? Order.ReceiptTime
                : BeijingTime.StartOfDayUnix(rd.ToDateTime(TimeOnly.MinValue));
        }

        var unpricedTip = IsReceivableType && UnpricedCount > 0
            ? $"注意：当前含 {UnpricedCount} 项 0 元未定价物料，审核通过后应收将暂挂 pending。"
            : null;

        string? savePartnerDefault = null;
        if (NeedsExplicitTaxConfirm && !string.IsNullOrWhiteSpace(Order.PartnerDefaultTaxMode))
        {
            var inc = Lines.Where(l => l.TaxIncluded).ToList();
            var exc = Lines.Where(l => !l.TaxIncluded).ToList();
            var taxRes = await _dialogs.ShowTaxConfirmAsync(new LinuxTaxConfirmRequest(
                PartnerKindLabel: "客户",
                PartnerName: Order.CustomerName,
                PartnerDefaultTaxMode: PartnerDefaultTaxMode,
                HeaderTaxMode: effectiveTax,
                IncludedLineCount: inc.Count,
                ExcludedLineCount: exc.Count,
                IncludedAmount: inc.Sum(l => l.LineAmount),
                ExcludedAmount: exc.Sum(l => l.LineAmount),
                CanSavePartnerDefault: _canEditCustomer,
                ExtraWarning: unpricedTip,
                ConfirmButtonText: "确认核价入账"));
            if (!taxRes.Confirmed) return;
            savePartnerDefault = taxRes.SavePartnerDefaultMode;
        }
        else
        {
            var msg = $"确认核价审核通过？\n单号：{Order.Code}\n客户：{Order.CustomerName}\n合计金额：{TotalOrderAmountText}（开票池：{TaxableAmountText}）"
                      + (unpricedTip is not null ? $"\n\n{unpricedTip}" : string.Empty);
            if (!await _dialogs.ConfirmAsync("财务核价入账确认", msg, warning: IsReceivableType && UnpricedCount > 0)) return;
        }

        var req = new OutboundFinanceApproveRequest
        {
            Code = Order.Code,
            RevisionNo = Order.RevisionNo,
            Type = SelectedType,
            OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
            TaxMode = effectiveTax,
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
            if (!string.IsNullOrWhiteSpace(savePartnerDefault))
            {
                try { await _apiClient.SetCustomerDefaultTaxModeAsync(Order.CustomerId, savePartnerDefault); } catch { }
            }
            RequestClose?.Invoke(true);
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
        var reason = await _dialogs.PromptTextAsync(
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
            RequestClose?.Invoke(true);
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

    [RelayCommand]
    private void Cancel()
    {
        if (!IsBusy) RequestClose?.Invoke(false);
    }

    private static decimal ParseNonNegative(string? text)
        => TryParseNonNegative(text, out var v) ? v : 0m;

    private static bool TryParseNonNegative(string? text, out decimal value)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed)) { value = 0m; return true; }
        return MoneyPrecision.TryParseStrictDecimal(trimmed, out value) && value >= 0m;
    }

    public void Dispose()
    {
        CurrentAnnexBitmap?.Dispose();
        CurrentAnnexBitmap = null;
    }
}
