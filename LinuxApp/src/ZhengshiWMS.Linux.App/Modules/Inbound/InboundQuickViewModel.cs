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

public sealed partial class InboundQuickLineVm : ObservableObject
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

    public InboundQuickLineVm(string materialId, string name, string model, string specification, string unit, decimal? quantity, Action onChanged)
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

/// <summary>
/// 仓库一步入库（无价、免选仓位）与修改未核价入库单弹窗 ViewModel。
/// 新选物料行严禁默认数量为 1，必须显式录入正数。
/// </summary>
public sealed partial class InboundQuickViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly InboundReceiptItem? _editingReceipt;
    private bool _initializing;

    public bool IsEdit => _editingReceipt is not null && !string.IsNullOrWhiteSpace(_editingReceipt.Id);
    public IReadOnlyList<string> TypeOptions { get; } = InboundTypes.Creatable;
    public ObservableCollection<SupplierItem> Suppliers { get; } = [];
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<InboundRecentSupplierItem> RecentSuppliers { get; } = [];
    public ObservableCollection<InboundPartnerMaterialItem> PartnerMaterials { get; } = [];
    public ObservableCollection<InboundQuickLineVm> Lines { get; } = [];
    public ObservableCollection<VoucherAnnexItemVm> Attachments { get; } = [];

    [ObservableProperty] private string _selectedType = InboundTypes.Purchase;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _receivingDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _code = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private bool _isUncertainLocked;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => IsEdit ? $"修改未核价入库单 · {_editingReceipt!.Code}" : "仓库一步入库（无价）";
    public bool HasRejectReason => IsEdit && !string.IsNullOrWhiteSpace(_editingReceipt?.RejectReason);
    public string RejectBanner => HasRejectReason ? $"财务退回原因：{_editingReceipt!.RejectReason}" : string.Empty;
    public bool IsReturn => InboundDomainHelper.IsReturnType(SelectedType);
    public bool IsSupplierMode => !IsReturn;
    public bool HasRecentSuppliers => IsSupplierMode && RecentSuppliers.Count > 0;
    public bool HasPartnerMaterials => PartnerMaterials.Count > 0;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool CanSubmit => !IsSubmitting && !IsUploading && !IsUncertainLocked;
    public string SubmitButtonText => IsEdit ? "保存修改" : "确认无价入库";
    public string TotalQuantityText => InboundDomainHelper.FormatTotalQuantitySummary(Lines.Select(l => (l.Unit, l.Quantity ?? 0m)));
    public string AnnexSummaryText => Attachments.Count > 0 ? $"已上传 {Attachments.Count} 张送货单/回单照片" : "暂未上传单据照片";

    public event Action<bool>? RequestClose;

    public InboundQuickViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, InboundReceiptItem? editingReceipt = null)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _editingReceipt = editingReceipt;

        if (IsEdit && editingReceipt is not null)
        {
            _selectedType = InboundTypes.Creatable.Contains(editingReceipt.Type, StringComparer.Ordinal)
                ? editingReceipt.Type
                : InboundTypes.Purchase;
            _code = editingReceipt.Code ?? string.Empty;
            _remark = editingReceipt.Remark ?? string.Empty;
            _receivingDateText = editingReceipt.ReceivingDate > 0
                ? BeijingTime.FormatDate(editingReceipt.ReceivingDate)
                : BeijingTime.FormatDate(BeijingTime.Today);

            foreach (var m in InboundDomainHelper.SortedMaterials(editingReceipt))
            {
                var qty = m.EffectiveQuantity;
                Lines.Add(new InboundQuickLineVm(m.Id, m.Name, m.Model, m.Specification, m.Unit, qty > 0m ? qty : null, NotifySummary));
            }
            RebuildAttachmentItems(editingReceipt.Annex);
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
            OnPropertyChanged(nameof(HasRecentSuppliers));

            if (IsEdit && _editingReceipt is not null)
            {
                if (!string.IsNullOrWhiteSpace(_editingReceipt.SupplierId))
                {
                    SelectedSupplier = Suppliers.FirstOrDefault(s => string.Equals(s.Id, _editingReceipt.SupplierId, StringComparison.Ordinal));
                }
                if (!string.IsNullOrWhiteSpace(_editingReceipt.CustomerId))
                {
                    SelectedCustomer = Customers.FirstOrDefault(c => string.Equals(c.Id, _editingReceipt.CustomerId, StringComparison.Ordinal));
                }
                if (!string.IsNullOrWhiteSpace(_editingReceipt.OperatingEntityId))
                {
                    SelectedOperatingEntity = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, _editingReceipt.OperatingEntityId, StringComparison.Ordinal));
                }
            }
            SelectedOperatingEntity ??= OperatingEntities.FirstOrDefault(e => e.IsDefault) ?? OperatingEntities.FirstOrDefault();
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

        await LoadPartnerMaterialsAsync();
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
        OnPropertyChanged(nameof(HasRecentSuppliers));
        if (!_initializing)
        {
            _ = LoadPartnerMaterialsAsync();
        }
    }

    partial void OnSelectedSupplierChanged(SupplierItem? value)
    {
        if (!_initializing && value is not null)
        {
            if (!string.IsNullOrWhiteSpace(value.OperatingEntityId))
            {
                var matched = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, value.OperatingEntityId, StringComparison.Ordinal));
                if (matched is not null) SelectedOperatingEntity = matched;
            }
            _ = LoadPartnerMaterialsAsync();
        }
    }

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        if (!_initializing && value is not null)
        {
            if (!string.IsNullOrWhiteSpace(value.OperatingEntityId))
            {
                var matched = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, value.OperatingEntityId, StringComparison.Ordinal));
                if (matched is not null) SelectedOperatingEntity = matched;
            }
            _ = LoadPartnerMaterialsAsync();
        }
    }

    partial void OnIsSubmittingChanged(bool value) => OnPropertyChanged(nameof(CanSubmit));
    partial void OnIsUploadingChanged(bool value) => OnPropertyChanged(nameof(CanSubmit));
    partial void OnIsUncertainLockedChanged(bool value) => OnPropertyChanged(nameof(CanSubmit));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private async Task LoadPartnerMaterialsAsync()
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
    }

    [RelayCommand]
    private void PickRecentSupplier(InboundRecentSupplierItem? recent)
    {
        if (recent is null) return;
        var match = Suppliers.FirstOrDefault(s => string.Equals(s.Id, recent.SupplierId, StringComparison.Ordinal));
        if (match is not null) SelectedSupplier = match;
    }

    [RelayCommand]
    private void AddPartnerMaterial(InboundPartnerMaterialItem? item)
    {
        if (item is null) return;
        if (Lines.Any(l => string.Equals(l.MaterialId, item.MaterialId, StringComparison.Ordinal))) return;
        // 严禁默认数量为 1
        Lines.Add(new InboundQuickLineVm(item.MaterialId, item.Name, item.Model, item.Specification, item.Unit, null, NotifySummary));
        NotifySummary();
    }

    [RelayCommand]
    private async Task PickMaterialsAsync()
    {
        var existing = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        var picked = await _dialogs.PickMaterialsAsync(existing);
        if (picked is null || picked.Count == 0) return;
        foreach (var m in picked)
        {
            if (Lines.Any(l => string.Equals(l.MaterialId, m.Id, StringComparison.Ordinal))) continue;
            // 严禁默认数量为 1
            Lines.Add(new InboundQuickLineVm(m.Id, m.Name, m.Model, m.Specification, m.Unit, null, NotifySummary));
        }
        NotifySummary();
    }

    [RelayCommand]
    private void RemoveLine(InboundQuickLineVm? line)
    {
        if (line is null) return;
        Lines.Remove(line);
        NotifySummary();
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
            ErrorMessage = $"上传单据照片失败：{ApiErrorFormatter.Format(ex)}";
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
        var remaining = Attachments.Where(a => !string.Equals(a.Key, annex.Key, StringComparison.Ordinal)).Select(a => a.Key).ToList();
        RebuildAttachmentItems(remaining);
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (!CanSubmit) return;
        ErrorMessage = string.Empty;

        if (IsReturn && SelectedCustomer is null)
        {
            ErrorMessage = "退货入库必须选择退货客户。";
            return;
        }
        if (IsSupplierMode && SelectedSupplier is null)
        {
            ErrorMessage = "请选择供应商。";
            return;
        }
        if (!BeijingTime.TryParseDate(ReceivingDateText?.Trim() ?? string.Empty, out var recDate))
        {
            ErrorMessage = "入库日期格式不正确，请使用 YYYY-MM-DD。";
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
                ErrorMessage = $"物料「{l.TitleDisplay}」的数量必须为大于 0 的有效数字。";
                return;
            }
        }

        var dateStr = recDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var materials = Lines.Select(l => new InboundSimpleMaterial { MaterialId = l.MaterialId, Quantity = l.Quantity!.Value }).ToList();
        var annexKeys = Attachments.Select(a => a.Key).ToList();

        IsSubmitting = true;
        try
        {
            if (IsEdit && _editingReceipt is not null)
            {
                await _apiClient.UpdateInboundReceiptAsync(new InboundReceiptUpdateRequest
                {
                    Id = _editingReceipt.Id,
                    RevisionNo = _editingReceipt.RevisionNo,
                    Type = SelectedType,
                    SupplierId = IsSupplierMode ? SelectedSupplier?.Id : null,
                    CustomerId = IsReturn ? SelectedCustomer?.Id : null,
                    OperatingEntityId = SelectedOperatingEntity?.Id,
                    ReceivingDate = dateStr,
                    Materials = materials,
                    Annex = annexKeys,
                    Remark = Remark?.Trim() ?? string.Empty
                });
            }
            else
            {
                await _apiClient.AddInboundReceiptAsync(new InboundReceiptAddRequest
                {
                    Code = string.IsNullOrWhiteSpace(Code) ? null : Code.Trim(),
                    Type = SelectedType,
                    SupplierId = IsSupplierMode ? SelectedSupplier?.Id : null,
                    CustomerId = IsReturn ? SelectedCustomer?.Id : null,
                    OperatingEntityId = SelectedOperatingEntity?.Id,
                    ReceivingDate = dateStr,
                    Materials = materials,
                    Annex = annexKeys,
                    Remark = Remark?.Trim() ?? string.Empty
                });
            }
            RequestClose?.Invoke(true);
        }
        catch (ApiBusinessException ex)
        {
            ErrorMessage = ex.Code == 409
                ? "单据已被他人修改（版本冲突），请关闭后刷新列表重新打开。"
                : ApiErrorFormatter.Format(ex);
        }
        catch (Exception ex)
        {
            if (!IsEdit)
            {
                IsUncertainLocked = true;
                ErrorMessage = $"网络异常导致提交结果未确认：{ApiErrorFormatter.Format(ex)}。为防止重复开单已锁定提交按钮，请关闭后刷新列表核对。";
            }
            else
            {
                ErrorMessage = $"保存失败：{ApiErrorFormatter.Format(ex)}";
            }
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

    private void NotifySummary() => OnPropertyChanged(nameof(TotalQuantityText));
}
