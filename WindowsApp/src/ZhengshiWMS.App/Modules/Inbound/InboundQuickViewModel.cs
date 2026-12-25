using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Modules.Outbound;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

public sealed partial class QuickInboundLineVm : ObservableObject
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

    public bool HasInvalidQuantity { get; private set; }
    public string TitleDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SubDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";

    public QuickInboundLineVm(string materialId, string name, string model, string specification, string unit, decimal? quantity, Action onChanged)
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
        _syncing = false;
    }

    [RelayCommand]
    private void StepQuantity(string? deltaText)
    {
        if (!decimal.TryParse(deltaText, NumberStyles.Number, CultureInfo.InvariantCulture, out var delta)) return;
        var next = (Quantity ?? 0m) + delta;
        Quantity = next > 0m ? next : 1m;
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
        _onChanged();
    }
}

public sealed record HistoryReceiptOption(InboundReceiptItem Receipt, string DisplayLabel);

/// <summary>
/// 仓库一步入库（无价、免选仓位 · 适老化三步引导）与修改未核价入库单 ViewModel
/// （1:1 对齐 web/src/views/inbound/receipt/components/QuickInbound.vue）。
/// </summary>
public sealed partial class InboundQuickViewModel : ObservableObject, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly InboundReceiptItem? _editingReceipt;
    private int _historySeq;
    private bool _initializing;

    public bool IsEdit => _editingReceipt is not null && !string.IsNullOrWhiteSpace(_editingReceipt.Id);
    public IReadOnlyList<string> TypeOptions { get; } = InboundTypes.Creatable;
    public ObservableCollection<SupplierItem> Suppliers { get; } = [];
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<InboundRecentSupplierItem> RecentSuppliers { get; } = [];
    public ObservableCollection<HistoryReceiptOption> HistoryReceipts { get; } = [];
    public ObservableCollection<InboundPartnerMaterialItem> PartnerMaterials { get; } = [];
    public OutboundMaterialSearchViewModel MaterialSearch { get; }
    public ObservableCollection<QuickInboundLineVm> Lines { get; } = [];
    public ObservableCollection<AttachmentItemModel> Attachments { get; } = [];

    [ObservableProperty] private int _activeStep; // 0: 选往来单位, 1: 选货物, 2: 填数量并传单
    [ObservableProperty] private string _selectedType = InboundTypes.Purchase;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private DateTime? _receivingDate = BeijingTime.Today;
    [ObservableProperty] private string _code = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private HistoryReceiptOption? _selectedHistoryReceipt;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private bool _isUncertainLocked;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _statusBanner = string.Empty;

    public string WindowTitle => IsEdit ? $"修改未核价入库单 · {_editingReceipt!.Code}" : "仓库一步入库（无价）";
    public bool HasRejectReason => IsEdit && !string.IsNullOrWhiteSpace(_editingReceipt?.RejectReason);
    public string RejectAlertTitle => HasRejectReason ? $"财务退回原因：{_editingReceipt!.RejectReason}" : string.Empty;

    public bool IsReturn => InboundDomainHelper.IsReturnType(SelectedType);
    public bool IsSupplierMode => !IsReturn;
    public string PartnerRoleLabel => IsReturn ? "退货客户" : "供应商";
    public string SelectedPartnerId => IsReturn ? (SelectedCustomer?.Id ?? string.Empty) : (SelectedSupplier?.Id ?? string.Empty);
    public string SelectedPartnerName => IsReturn ? (SelectedCustomer?.Name ?? string.Empty) : (SelectedSupplier?.Name ?? string.Empty);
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
    public string NextToStep2Text => Lines.Count > 0 ? $"下一步：填数量传照片（已选 {Lines.Count} 种）→" : "请先选至少 1 种货物";
    public bool CanSubmit => !IsSubmitting && !IsUploading && !IsUncertainLocked;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasStatusBanner => !string.IsNullOrWhiteSpace(StatusBanner);
    public string SubmitButtonText => IsEdit ? "保存修改" : "确认入库并提交核价";

    public string TotalQuantityText => InboundDomainHelper.FormatTotalQuantitySummary(
        Lines.Select(l => (l.Unit, l.Quantity ?? 0m)));
    public string AnnexSummaryText => Attachments.Count > 0 ? $"已传 {Attachments.Count} 张单据照片" : "暂未传单据照片";
    public string ReceivingDateDisplay => ReceivingDate.HasValue ? BeijingTime.FormatDate(ReceivingDate.Value) : "-";

    public event Action<string>? SavedSucceeded;

    public InboundQuickViewModel(IWmsApiClient apiClient, IDialogService dialogs, InboundReceiptItem? editingReceipt = null)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _editingReceipt = editingReceipt;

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

        if (IsEdit && editingReceipt is not null)
        {
            _selectedType = InboundTypes.Creatable.Contains(editingReceipt.Type, StringComparer.Ordinal)
                ? editingReceipt.Type
                : InboundTypes.Purchase;
            MaterialSearch.FrequentLabel = IsReturn ? "常退货物" : "常供货物";
            _code = editingReceipt.Code ?? string.Empty;
            _remark = editingReceipt.Remark ?? string.Empty;
            _receivingDate = editingReceipt.ReceivingDate > 0
                ? BeijingTime.FromUnix(editingReceipt.ReceivingDate).Date
                : BeijingTime.Today;

            foreach (var m in InboundDomainHelper.SortedMaterials(editingReceipt))
            {
                var qty = m.EffectiveQuantity;
                Lines.Add(new QuickInboundLineVm(m.Id, m.Name, m.Model, m.Specification, m.Unit, qty > 0m ? qty : null, NotifySummary));
            }
            foreach (var key in (editingReceipt.Annex ?? []).Where(k => !string.IsNullOrWhiteSpace(k)))
            {
                Attachments.Add(AttachmentItemModel.FromReference(key));
            }
            // 修改未核价入库单时直达第 3 步核对数量与附件
            if (Lines.Count > 0)
            {
                _activeStep = 2;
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
            var supTask = _apiClient.GetSuppliersAsync();
            var cusTask = _apiClient.GetCustomersAsync();
            var entTask = _apiClient.GetOperatingEntityOptionsAsync(IsEdit ? "all" : "active");
            var recentTask = SafeGetRecentSuppliersAsync();
            await Task.WhenAll(supTask, cusTask, entTask, recentTask);

            Suppliers.Clear();
            foreach (var s in await supTask) Suppliers.Add(s);

            Customers.Clear();
            foreach (var c in await cusTask) Customers.Add(c);

            OperatingEntities.Clear();
            foreach (var e in await entTask) OperatingEntities.Add(e);

            RecentSuppliers.Clear();
            foreach (var rs in await recentTask) RecentSuppliers.Add(rs);

            if (IsEdit && _editingReceipt is not null)
            {
                if (!string.IsNullOrWhiteSpace(_editingReceipt.SupplierId))
                {
                    var matchedSup = Suppliers.FirstOrDefault(s => string.Equals(s.Id, _editingReceipt.SupplierId, StringComparison.Ordinal));
                    if (matchedSup is null)
                    {
                        matchedSup = new SupplierItem { Id = _editingReceipt.SupplierId, Name = _editingReceipt.SupplierName };
                        Suppliers.Insert(0, matchedSup);
                    }
                    SelectedSupplier = matchedSup;
                }
                if (!string.IsNullOrWhiteSpace(_editingReceipt.CustomerId))
                {
                    var matchedCus = Customers.FirstOrDefault(c => string.Equals(c.Id, _editingReceipt.CustomerId, StringComparison.Ordinal));
                    if (matchedCus is null)
                    {
                        matchedCus = new CustomerItem { Id = _editingReceipt.CustomerId, Name = _editingReceipt.CustomerName };
                        Customers.Insert(0, matchedCus);
                    }
                    SelectedCustomer = matchedCus;
                }
                if (!string.IsNullOrWhiteSpace(_editingReceipt.OperatingEntityId))
                {
                    var ent = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, _editingReceipt.OperatingEntityId, StringComparison.Ordinal));
                    if (ent is null)
                    {
                        ent = new OperatingEntityOption
                        {
                            Id = _editingReceipt.OperatingEntityId,
                            Name = _editingReceipt.OperatingEntityDisplayName,
                            ShortName = _editingReceipt.OperatingEntityShortName
                        };
                        OperatingEntities.Add(ent);
                    }
                    SelectedOperatingEntity = ent;
                }
            }
            else
            {
                ApplyDefaultOperatingEntity(null);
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
            NotifyPartnerChanged();
        }

        if (HasPartner)
        {
            await LoadPartnerContextAsync();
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
            NotifyPartnerChanged();
            _ = LoadPartnerContextAsync();
        }
    }

    partial void OnSelectedSupplierChanged(SupplierItem? value)
    {
        if (!_initializing)
        {
            if (value is not null) ApplyDefaultOperatingEntity(value.OperatingEntityId);
            NotifyPartnerChanged();
            _ = LoadPartnerContextAsync();
        }
    }

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        if (!_initializing)
        {
            if (value is not null) ApplyDefaultOperatingEntity(value.OperatingEntityId);
            NotifyPartnerChanged();
            _ = LoadPartnerContextAsync();
        }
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

    private void NotifyPartnerChanged()
    {
        OnPropertyChanged(nameof(SelectedPartnerId));
        OnPropertyChanged(nameof(SelectedPartnerName));
        OnPropertyChanged(nameof(HasPartner));
        OnPropertyChanged(nameof(HasRecentSuppliers));
        OnPropertyChanged(nameof(CanAdvanceFromStep0));
    }

    private void NotifySummary()
    {
        OnPropertyChanged(nameof(CanAdvanceFromStep1));
        OnPropertyChanged(nameof(TotalQuantityText));
        OnPropertyChanged(nameof(AnnexSummaryText));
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
                if (IsEdit && string.Equals(r.Id, _editingReceipt?.Id, StringComparison.Ordinal)) continue;
                if (r.Materials is not { Count: > 0 }) continue;
                var d = BeijingTime.FormatDate(r.ReceivingDate > 0 ? r.ReceivingDate : r.CreatedAt);
                HistoryReceipts.Add(new HistoryReceiptOption(r, $"{r.Code}（{d} · {r.Materials.Count} 项）"));
            }

            var partnerMats = await matTask;
            foreach (var pm in partnerMats)
            {
                PartnerMaterials.Add(pm);
            }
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
        if (target == 2 && Lines.Count == 0)
        {
            ErrorMessage = "请至少选择一种实收货物。";
            ActiveStep = 1;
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
            Lines.Add(new QuickInboundLineVm(option.MaterialId, option.Name, option.Model, option.Specification, option.Unit, null, NotifySummary));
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
            Lines.Add(new QuickInboundLineVm(item.MaterialId, item.Name, item.Model, item.Specification, item.Unit, null, NotifySummary));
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
            Lines.Add(new QuickInboundLineVm(m.Id, m.Name, m.Model, m.Specification, m.Unit, qty > 0m ? qty : null, NotifySummary));
            added++;
        }
        SelectedHistoryReceipt = null;
        StatusBanner = added > 0 ? $"已从历史单 {opt.Receipt.Code} 复制 {added} 种货物" : "该历史单中的货物均已选中";
        NotifySummary();
    }

    [RelayCommand]
    private void RemoveLine(QuickInboundLineVm? line)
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
    private async Task UploadAnnexFilesAsync()
    {
        var files = _dialogs.PickImageFiles("上传供应商送货单 / 退货单照片（支持多选）");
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
            NotifySummary();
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
        var refs = Attachments.Select(a => a.Reference).ToList();
        _dialogs.ShowAttachments("送货单 / 退货单照片预览", refs);
    }

    [RelayCommand]
    private void RemoveAttachment(AttachmentItemModel? item)
    {
        if (item is null) return;
        Attachments.Remove(item);
        NotifySummary();
    }

    [RelayCommand]
    private void UnlockUncertainSubmit()
    {
        IsUncertainLocked = false;
        StatusBanner = "已解锁提交，请确认入库列表中未生成重复单据后再提交。";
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
            ErrorMessage = "请至少选择一种实收货物。";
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
        }

        IsSubmitting = true;
        try
        {
            var dateStr = BeijingTime.FormatDate(ReceivingDate!.Value);
            var annexList = Attachments.Select(a => a.Reference).ToList();
            var materials = Lines.Select(l => new InboundSimpleMaterial
            {
                MaterialId = l.MaterialId,
                Quantity = l.Quantity!.Value
            }).ToList();

            if (IsEdit && _editingReceipt is not null)
            {
                await _apiClient.UpdateInboundReceiptAsync(new InboundReceiptUpdateRequest
                {
                    Id = _editingReceipt.Id,
                    RevisionNo = _editingReceipt.RevisionNo,
                    Type = SelectedType,
                    SupplierId = IsReturn ? null : SelectedSupplier!.Id,
                    CustomerId = IsReturn ? SelectedCustomer!.Id : null,
                    OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                    ReceivingDate = dateStr,
                    Materials = materials,
                    Annex = annexList,
                    Remark = Remark?.Trim() ?? string.Empty
                });
                SavedSucceeded?.Invoke(_editingReceipt.Code);
            }
            else
            {
                var created = await _apiClient.AddInboundReceiptAsync(new InboundReceiptAddRequest
                {
                    Code = string.IsNullOrWhiteSpace(Code) ? null : Code.Trim(),
                    Type = SelectedType,
                    SupplierId = IsReturn ? null : SelectedSupplier!.Id,
                    CustomerId = IsReturn ? SelectedCustomer!.Id : null,
                    OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                    ReceivingDate = dateStr,
                    Materials = materials,
                    Annex = annexList,
                    Remark = Remark?.Trim() ?? string.Empty
                });
                SavedSucceeded?.Invoke(created.Code);
            }
        }
        catch (Exception ex) when (ApiErrorFormatter.IsUncertainWriteError(ex))
        {
            IsUncertainLocked = true;
            ErrorMessage = $"网络或服务异常导致入库提交结果未确认：{ApiErrorFormatter.Format(ex)} 为防止重复建单已锁定按钮，请先刷新入库单列表核对后再决定是否解锁重提。";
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

    public void Dispose() => MaterialSearch.Dispose();
}
