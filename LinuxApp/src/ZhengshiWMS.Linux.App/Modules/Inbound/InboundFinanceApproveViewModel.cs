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

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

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

    public bool HasInvalidQuantity { get; private set; }
    public bool HasInvalidPrice { get; private set; }
    public string TitleDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SubDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";
    public decimal LineAmount => (Quantity ?? 0m) * Price;
    public string SubtotalText => $"¥{OutboundDomainHelper.FormatMoney3(LineAmount)}";
    public bool IsUnpriced => Price <= 0m;
    public string ReferenceHintText => RefPrice is { Price: > 0m }
        ? $"参考 ¥{OutboundDomainHelper.FormatMoney3(RefPrice.Price)} ({BeijingTime.FormatDate(RefPrice.LastDate)})"
        : "查历史价";

    public InboundFinanceApproveLineVm(string materialId, string name, string model, string specification, string unit, decimal? quantity, decimal price, bool taxIncluded, Action onChanged)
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
        if (info.Price > 0m && Price <= 0m)
        {
            _syncing = true;
            HasInvalidPrice = false;
            Price = info.Price;
            PriceText = info.Price.ToString("0.###", CultureInfo.InvariantCulture);
            _syncing = false;
        }
        Notify();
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
        OnPropertyChanged(nameof(ReferenceHintText));
        _onChanged();
    }
}

/// <summary>
/// 入库财务左图右表核价入账与退回待改 ViewModel。
/// </summary>
public sealed partial class InboundFinanceApproveViewModel : ObservableObject, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly IAttachmentFileService _attachmentService;
    private readonly ILinuxDialogService _dialogs;
    private readonly bool _canEditSupplier;
    private readonly bool _canEditCustomer;
    private readonly HashSet<string> _originalAnnexSet = new(StringComparer.Ordinal);

    public InboundReceiptItem Receipt { get; }
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<CarrierItem> Carriers { get; } = [];
    public ObservableCollection<InboundFinanceApproveLineVm> Lines { get; } = [];
    public ObservableCollection<string> AnnexList { get; } = [];

    [ObservableProperty] private int _currentAnnexIndex;
    [ObservableProperty] private Bitmap? _currentAnnexBitmap;
    [ObservableProperty] private string _annexStatusText = "暂无送货单/回单附件";
    [ObservableProperty] private double _imageZoom = 1.0;
    [ObservableProperty] private double _imageRotation;

    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private CarrierItem? _selectedCarrier;
    [ObservableProperty] private string _receivingDateText;
    [ObservableProperty] private string _headerTaxMode = string.Empty;
    [ObservableProperty] private string _carrierCostText;
    [ObservableProperty] private string _otherCostText;
    [ObservableProperty] private string _remark;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public bool IsReturn => InboundDomainHelper.IsReturnType(Receipt.Type);
    public string WindowTitle => $"入库财务核价（左图右表）· {Receipt.Code}（{Receipt.PartnerDisplayName}）";
    public string PartnerRoleLabel => IsReturn ? "退货客户" : "供应商";
    public string PartnerDefaultTaxMode => TaxModes.NormalizePartnerDefault(Receipt.PartnerDefaultTaxMode);
    public string PartnerTaxBadgeText => $"{PartnerRoleLabel}：{Receipt.PartnerDisplayName} · 档案 {TaxModes.PartnerLabel(PartnerDefaultTaxMode)}";
    public string InfoBannerText => IsReturn
        ? "核价通过且全部定价后，将自动生成客户「退货冲减」流水冲减应收余额。"
        : "核价通过且全部定价后，将按物料总额自动生成供应商「采购应付」流水（不含运杂费）。";
    public string ApproveButtonText => IsReturn ? "核价通过并冲减应收" : "核价通过并记入应付";
    public string AnnexHeaderText => AnnexList.Count > 0 ? $"入库回单附件（{CurrentAnnexIndex + 1} / {AnnexList.Count}）" : "入库回单附件（0 张）";

    public bool IsHeaderTaxIncluded => string.Equals(HeaderTaxMode, TaxModes.Included, StringComparison.Ordinal);
    public bool IsHeaderTaxExcluded => string.Equals(HeaderTaxMode, TaxModes.Excluded, StringComparison.Ordinal);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public decimal TotalMaterialAmount => Lines.Sum(l => l.LineAmount);
    public decimal TotalTaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalMaterialAmount)}";
    public string TotalTaxableText => $"¥{OutboundDomainHelper.FormatMoney3(TotalTaxableAmount)}";

    public event Action<bool>? RequestClose;

    public InboundFinanceApproveViewModel(
        IWmsApiClient apiClient,
        IAttachmentFileService attachmentService,
        ILinuxDialogService dialogs,
        InboundReceiptItem receipt,
        bool canEditSupplier = false,
        bool canEditCustomer = false)
    {
        _apiClient = apiClient;
        _attachmentService = attachmentService;
        _dialogs = dialogs;
        _canEditSupplier = canEditSupplier;
        _canEditCustomer = canEditCustomer;
        Receipt = receipt;

        _receivingDateText = receipt.ReceivingDate > 0
            ? BeijingTime.FormatDate(receipt.ReceivingDate)
            : BeijingTime.FormatDate(BeijingTime.Today);
        _carrierCostText = receipt.CarrierCost > 0m ? receipt.CarrierCost.ToString("0.###", CultureInfo.InvariantCulture) : "0";
        _otherCostText = receipt.OtherCost > 0m ? receipt.OtherCost.ToString("0.###", CultureInfo.InvariantCulture) : "0";
        _remark = receipt.Remark ?? string.Empty;

        if (TaxModes.IsExplicitDocumentMode(receipt.TaxMode))
        {
            _headerTaxMode = receipt.TaxMode;
        }
        else if (TaxModes.IsExplicitDocumentMode(PartnerDefaultTaxMode))
        {
            _headerTaxMode = PartnerDefaultTaxMode;
        }

        var defaultInc = !string.Equals(_headerTaxMode, TaxModes.Excluded, StringComparison.Ordinal);
        foreach (var m in InboundDomainHelper.SortedMaterials(receipt))
        {
            var inc = TaxModes.IsExplicitDocumentMode(m.TaxMode)
                ? string.Equals(m.TaxMode, TaxModes.Included, StringComparison.Ordinal)
                : defaultInc;
            Lines.Add(new InboundFinanceApproveLineVm(m.Id, m.Name, m.Model, m.Specification, m.Unit, m.EffectiveQuantity, m.Price, inc, NotifyTotals));
        }

        foreach (var k in (receipt.Annex ?? []).Where(k => !string.IsNullOrWhiteSpace(k)))
        {
            AnnexList.Add(k);
            _originalAnnexSet.Add(k);
        }
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var entTask = _apiClient.GetOperatingEntityOptionsAsync("all");
            var carTask = _apiClient.GetCarriersAsync(page: 1, size: 100);
            var priceTask = SafeLoadLatestPricesAsync();
            await Task.WhenAll(entTask, carTask, priceTask);

            OperatingEntities.Clear();
            foreach (var e in await entTask) OperatingEntities.Add(e);
            SelectedOperatingEntity = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, Receipt.OperatingEntityId, StringComparison.Ordinal))
                                      ?? OperatingEntities.FirstOrDefault(e => e.IsDefault)
                                      ?? OperatingEntities.FirstOrDefault();

            Carriers.Clear();
            Carriers.Add(new CarrierItem { Id = string.Empty, Name = "无承运商" });
            foreach (var c in (await carTask).List ?? []) Carriers.Add(c);
            SelectedCarrier = Carriers.FirstOrDefault(c => string.Equals(c.Id, Receipt.CarrierId, StringComparison.Ordinal)) ?? Carriers[0];

            var latestMap = (await priceTask).ToDictionary(x => x.MaterialId, StringComparer.Ordinal);
            foreach (var line in Lines)
            {
                if (latestMap.TryGetValue(line.MaterialId, out var info)) line.ApplyReferencePrice(info);
            }
            NotifyTotals();

            if (AnnexList.Count > 0)
            {
                await LoadAnnexAtAsync(0);
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载核价资料失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task<IReadOnlyList<InboundLatestPriceItem>> SafeLoadLatestPricesAsync()
    {
        var ids = Lines.Select(l => l.MaterialId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) return [];
        try
        {
            return await _apiClient.GetInboundLatestPricesAsync(new InboundLatestPricesRequest
            {
                Type = Receipt.Type,
                SupplierId = !IsReturn ? Receipt.SupplierId : null,
                CustomerId = IsReturn ? Receipt.CustomerId : null,
                MaterialIds = ids
            });
        }
        catch { return []; }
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

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private async Task LoadAnnexAtAsync(int idx)
    {
        if (AnnexList.Count == 0)
        {
            CurrentAnnexBitmap?.Dispose();
            CurrentAnnexBitmap = null;
            AnnexStatusText = "暂无送货单/回单附件";
            OnPropertyChanged(nameof(AnnexHeaderText));
            return;
        }
        CurrentAnnexIndex = Math.Clamp(idx, 0, AnnexList.Count - 1);
        ImageZoom = 1.0;
        ImageRotation = 0;
        OnPropertyChanged(nameof(AnnexHeaderText));
        AnnexStatusText = "正在加载高清回单……";
        try
        {
            var reference = AnnexList[CurrentAnnexIndex];
            if (_attachmentService.IsImageReference(reference))
            {
                var localPath = await _attachmentService.DownloadToPreviewCacheAsync(reference);
                var next = new Bitmap(localPath);
                CurrentAnnexBitmap?.Dispose();
                CurrentAnnexBitmap = next;
                AnnexStatusText = string.Empty;
            }
            else
            {
                CurrentAnnexBitmap?.Dispose();
                CurrentAnnexBitmap = null;
                AnnexStatusText = $"非图片附件（{_attachmentService.ResolveFileName(reference)}），请点「全屏查看」外部打开。";
            }
        }
        catch (Exception ex)
        {
            CurrentAnnexBitmap?.Dispose();
            CurrentAnnexBitmap = null;
            AnnexStatusText = $"回单加载失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    [RelayCommand] private Task PrevAnnexAsync() => AnnexList.Count > 1 ? LoadAnnexAtAsync((CurrentAnnexIndex - 1 + AnnexList.Count) % AnnexList.Count) : Task.CompletedTask;
    [RelayCommand] private Task NextAnnexAsync() => AnnexList.Count > 1 ? LoadAnnexAtAsync((CurrentAnnexIndex + 1) % AnnexList.Count) : Task.CompletedTask;
    [RelayCommand] private void ZoomIn() => ImageZoom = Math.Min(3.0, Math.Round(ImageZoom + 0.25, 2));
    [RelayCommand] private void ZoomOut() => ImageZoom = Math.Max(0.5, Math.Round(ImageZoom - 0.25, 2));
    [RelayCommand] private void RotateImage() => ImageRotation = (ImageRotation + 90) % 360;
    [RelayCommand] private Task OpenFullAnnexAsync() => AnnexList.Count > 0 ? _dialogs.ShowAttachmentsAsync($"入库回单 · {Receipt.Code}", AnnexList.ToList(), CurrentAnnexIndex) : Task.CompletedTask;

    [RelayCommand]
    private async Task UploadSupplementalAnnexAsync()
    {
        if (IsUploading) return;
        var paths = await _dialogs.PickImageFilesAsync("选择补充入库回单照片");
        if (paths is null || paths.Count == 0) return;

        IsUploading = true;
        try
        {
            foreach (var p in paths)
            {
                var key = await _apiClient.UploadScopedImageAsync(p, ClientConstants.InboundReceiptImageScope);
                if (!string.IsNullOrWhiteSpace(key)) AnnexList.Add(key);
            }
            await LoadAnnexAtAsync(AnnexList.Count - 1);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"补传附件失败：{ApiErrorFormatter.Format(ex)}";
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
        var cur = AnnexList[CurrentAnnexIndex];
        if (_originalAnnexSet.Contains(cur))
        {
            await _dialogs.ShowInfoAsync("保留原件", "仓库原传回单照片受保护不可直接移除，仅可移除本次核价新补传的附件。");
            return;
        }
        AnnexList.RemoveAt(CurrentAnnexIndex);
        await LoadAnnexAtAsync(Math.Min(CurrentAnnexIndex, Math.Max(0, AnnexList.Count - 1)));
    }

    [RelayCommand]
    private void SelectTaxMode(string? mode)
    {
        if (TaxModes.IsExplicitDocumentMode(mode)) HeaderTaxMode = mode!;
    }

    [RelayCommand]
    private async Task QueryPriceHistoryAsync(InboundFinanceApproveLineVm? line)
    {
        if (line is null) return;
        try
        {
            var hist = await _apiClient.GetInboundPriceHistoryAsync(
                Receipt.Type,
                line.MaterialId,
                !IsReturn ? Receipt.SupplierId : null,
                IsReturn ? Receipt.CustomerId : null);
            if (hist.Count == 0)
            {
                await _dialogs.ShowInfoAsync("无历史价记录", $"物料「{line.TitleDisplay}」暂无历史入库单价。");
                return;
            }
            var top = hist[0];
            var summary = string.Join("\n", hist.Take(6).Select(h =>
                $"• ¥{OutboundDomainHelper.FormatUnitPrice(h.Price)}（{TaxModes.Label(h.TaxMode)}） · {BeijingTime.FormatDate(h.Since)} · 单号 {(string.IsNullOrWhiteSpace(h.OrderCode) ? "—" : h.OrderCode)}"));
            if (await _dialogs.ConfirmAsync($"历史入库单价 · {line.TitleDisplay}", $"{summary}\n\n是否采用最新历史价 ¥{OutboundDomainHelper.FormatUnitPrice(top.Price)}？"))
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
    private async Task ApproveAsync()
    {
        if (IsSubmitting) return;
        ErrorMessage = string.Empty;

        if (!BeijingTime.TryParseDate(ReceivingDateText?.Trim() ?? string.Empty, out var recDate))
        {
            ErrorMessage = "入库日期格式不正确，请使用 YYYY-MM-DD。";
            return;
        }
        if (!TaxModes.IsExplicitDocumentMode(HeaderTaxMode))
        {
            ErrorMessage = "请先明确选择本单计税方式（含税 / 未税）。";
            return;
        }
        if (!TryParseNonNegative(CarrierCostText, out var carrierCost)
            || !TryParseNonNegative(OtherCostText, out var otherCost))
        {
            ErrorMessage = "运费与其他费用必须为非负金额。";
            return;
        }
        foreach (var l in Lines)
        {
            if (l.HasInvalidQuantity || !l.Quantity.HasValue || l.Quantity.Value <= 0m)
            {
                ErrorMessage = $"物料「{l.TitleDisplay}」数量必须大于 0。";
                return;
            }
            if (l.HasInvalidPrice || l.Price < 0m)
            {
                ErrorMessage = $"物料「{l.TitleDisplay}」单价必须为非负数字。";
                return;
            }
        }

        var incCount = Lines.Count(l => l.TaxIncluded);
        var excCount = Lines.Count - incCount;
        var incAmt = Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
        var excAmt = TotalMaterialAmount - incAmt;
        var partnerId = IsReturn ? Receipt.CustomerId : Receipt.SupplierId;
        var canSaveDefault = !string.IsNullOrWhiteSpace(partnerId)
                             && string.Equals(PartnerDefaultTaxMode, TaxModes.Unset, StringComparison.Ordinal)
                             && (IsReturn ? _canEditCustomer : _canEditSupplier);
        var unpricedCount = Lines.Count(l => l.Price <= 0m);

        var confirm = await _dialogs.ShowTaxConfirmAsync(new LinuxTaxConfirmRequest(
            PartnerKindLabel: PartnerRoleLabel,
            PartnerName: Receipt.PartnerDisplayName,
            PartnerDefaultTaxMode: PartnerDefaultTaxMode,
            HeaderTaxMode: HeaderTaxMode,
            IncludedLineCount: incCount,
            ExcludedLineCount: excCount,
            IncludedAmount: incAmt,
            ExcludedAmount: excAmt,
            CanSavePartnerDefault: canSaveDefault,
            ExtraWarning: unpricedCount > 0 ? $"尚有 {unpricedCount} 项单价为 0，核价后将标记为待补价。" : null,
            ConfirmButtonText: ApproveButtonText));
        if (!confirm.Confirmed) return;

        IsSubmitting = true;
        try
        {
            await _apiClient.FinanceApproveInboundAsync(new InboundFinanceApproveRequest
            {
                Id = Receipt.Id,
                RevisionNo = Receipt.RevisionNo,
                Type = Receipt.Type,
                SupplierId = !IsReturn ? Receipt.SupplierId : null,
                CustomerId = IsReturn ? Receipt.CustomerId : null,
                OperatingEntityId = SelectedOperatingEntity?.Id,
                TaxMode = HeaderTaxMode,
                ReceivingDate = recDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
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

            if (!string.IsNullOrWhiteSpace(confirm.SavePartnerDefaultMode) && !string.IsNullOrWhiteSpace(partnerId))
            {
                try
                {
                    if (IsReturn) await _apiClient.SetCustomerDefaultTaxModeAsync(partnerId, confirm.SavePartnerDefaultMode);
                    else await _apiClient.SetSupplierDefaultTaxModeAsync(partnerId, confirm.SavePartnerDefaultMode);
                }
                catch { }
            }

            RequestClose?.Invoke(true);
        }
        catch (ApiBusinessException ex)
        {
            ErrorMessage = ex.Code == 409 ? "入库单版本冲突（已被他人修改），请关闭后刷新重进。" : ApiErrorFormatter.Format(ex);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"核价提交失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private async Task RejectAsync()
    {
        if (IsSubmitting) return;
        var reason = await _dialogs.PromptTextAsync(
            title: $"退回入库单 · {Receipt.Code}",
            prompt: "请填写退回原因（将展示在仓库纸单顶部，便于仓库修改后重提）：",
            placeholder: "例如：实物数量与回单不符 / 缺少清晰回单照片",
            confirmButtonText: "确认退回",
            required: true,
            requiredMessage: "退回原因不能为空");
        if (string.IsNullOrWhiteSpace(reason)) return;

        IsSubmitting = true;
        ErrorMessage = string.Empty;
        try
        {
            await _apiClient.FinanceRejectInboundAsync(new InboundFinanceRejectRequest
            {
                Id = Receipt.Id,
                RevisionNo = Receipt.RevisionNo,
                Reason = reason.Trim()
            });
            RequestClose?.Invoke(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"退回失败：{ApiErrorFormatter.Format(ex)}";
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

    private void NotifyTotals()
    {
        OnPropertyChanged(nameof(TotalMaterialAmount));
        OnPropertyChanged(nameof(TotalTaxableAmount));
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(TotalTaxableText));
    }

    public void Dispose()
    {
        CurrentAnnexBitmap?.Dispose();
        CurrentAnnexBitmap = null;
    }

    private static bool TryParseNonNegative(string? text, out decimal result)
    {
        var t = (text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(t)) { result = 0m; return true; }
        return MoneyPrecision.TryParseStrictDecimal(t, out result) && result >= 0m;
    }
}
