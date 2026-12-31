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

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public sealed partial class InvoiceEditViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly bool _isSupplier;
    private readonly string? _editingId;
    private readonly long? _editingVersion;
    private readonly string _initialPartnerId;
    private readonly string _initialEntityId;
    private readonly string _idempotencyKey = Guid.NewGuid().ToString("N");
    private bool _syncingAmounts;

    public bool IsSupplier => _isSupplier;
    public bool IsCustomer => !_isSupplier;
    public bool IsEdit => !string.IsNullOrWhiteSpace(_editingId);

    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<SupplierItem> Suppliers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<VoucherAnnexItemVm> Attachments { get; } = [];
    public IReadOnlyList<decimal> CommonTaxRates { get; } = FinanceDocumentStatuses.CommonTaxRates;

    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _invoiceNumber = string.Empty;
    [ObservableProperty] private string _invoiceDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private decimal _selectedTaxRate = 13m;
    [ObservableProperty] private string _totalAmountText = string.Empty;
    [ObservableProperty] private string _amountExclTaxText = string.Empty;
    [ObservableProperty] private string _taxAmountText = string.Empty;
    [ObservableProperty] private string _relatedCodesText = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string KindLabel => _isSupplier ? "进项发票" : "销项发票";
    public string WindowTitle => IsEdit ? $"编辑{KindLabel} · {InvoiceNumber}" : $"登记{KindLabel}";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public string AnnexSummaryText => Attachments.Count > 0 ? $"已传 {Attachments.Count} 份发票影像" : "暂未上传发票照片/PDF";

    public event Action<bool>? RequestClose;

    public InvoiceEditViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, CustomerInvoiceItem? editing)
        : this(apiClient, dialogs, isSupplier: false, editing?.Id, editing?.Version, editing?.CustomerId ?? string.Empty, editing?.OperatingEntityId ?? string.Empty)
    {
        if (editing is not null)
        {
            _invoiceNumber = editing.InvoiceNumber;
            _invoiceDateText = editing.InvoiceDate > 0 ? BeijingTime.FormatDate(editing.InvoiceDate) : BeijingTime.FormatDate(BeijingTime.Today);
            _selectedTaxRate = editing.TaxRate;
            _syncingAmounts = true;
            _totalAmountText = editing.TotalAmount.ToString("0.##", CultureInfo.InvariantCulture);
            _amountExclTaxText = editing.AmountExcludingTax.ToString("0.##", CultureInfo.InvariantCulture);
            _taxAmountText = editing.TaxAmount.ToString("0.##", CultureInfo.InvariantCulture);
            _syncingAmounts = false;
            _relatedCodesText = string.Join(", ", editing.RelatedCodes ?? []);
            _remark = editing.Remark ?? string.Empty;
            RebuildAttachments(editing.Annex);
        }
    }

    public InvoiceEditViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, SupplierInvoiceItem? editing)
        : this(apiClient, dialogs, isSupplier: true, editing?.Id, editing?.Version, editing?.SupplierId ?? string.Empty, editing?.OperatingEntityId ?? string.Empty)
    {
        if (editing is not null)
        {
            _invoiceNumber = editing.InvoiceNumber;
            _invoiceDateText = editing.InvoiceDate > 0 ? BeijingTime.FormatDate(editing.InvoiceDate) : BeijingTime.FormatDate(BeijingTime.Today);
            _selectedTaxRate = editing.TaxRate;
            _syncingAmounts = true;
            _totalAmountText = editing.TotalAmount.ToString("0.##", CultureInfo.InvariantCulture);
            _amountExclTaxText = editing.AmountExcludingTax.ToString("0.##", CultureInfo.InvariantCulture);
            _taxAmountText = editing.TaxAmount.ToString("0.##", CultureInfo.InvariantCulture);
            _syncingAmounts = false;
            _relatedCodesText = string.Join(", ", editing.RelatedCodes ?? []);
            _remark = editing.Remark ?? string.Empty;
            RebuildAttachments(editing.Annex);
        }
    }

    private InvoiceEditViewModel(
        IWmsApiClient apiClient,
        ILinuxDialogService dialogs,
        bool isSupplier,
        string? editingId,
        long? editingVersion,
        string initialPartnerId,
        string initialEntityId)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _isSupplier = isSupplier;
        _editingId = editingId;
        _editingVersion = editingVersion;
        _initialPartnerId = initialPartnerId;
        _initialEntityId = initialEntityId;
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var entTask = _apiClient.GetOperatingEntityOptionsAsync(IsEdit ? "all" : "active");
            if (_isSupplier)
            {
                var supTask = _apiClient.GetSuppliersAsync();
                await Task.WhenAll(supTask, entTask);
                Suppliers.Clear();
                foreach (var s in await supTask) Suppliers.Add(s);
                if (!string.IsNullOrWhiteSpace(_initialPartnerId))
                    SelectedSupplier = Suppliers.FirstOrDefault(s => string.Equals(s.Id, _initialPartnerId, StringComparison.Ordinal));
            }
            else
            {
                var cusTask = _apiClient.GetCustomersAsync();
                await Task.WhenAll(cusTask, entTask);
                Customers.Clear();
                foreach (var c in await cusTask) Customers.Add(c);
                if (!string.IsNullOrWhiteSpace(_initialPartnerId))
                    SelectedCustomer = Customers.FirstOrDefault(c => string.Equals(c.Id, _initialPartnerId, StringComparison.Ordinal));
            }

            OperatingEntities.Clear();
            foreach (var e in await entTask) OperatingEntities.Add(e);
            if (!string.IsNullOrWhiteSpace(_initialEntityId))
                SelectedOperatingEntity = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, _initialEntityId, StringComparison.Ordinal));
            SelectedOperatingEntity ??= OperatingEntities.FirstOrDefault(e => e.IsDefault) ?? OperatingEntities.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载基础资料失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        if (!IsEdit && value is not null && !string.IsNullOrWhiteSpace(value.OperatingEntityId))
        {
            var ent = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, value.OperatingEntityId, StringComparison.Ordinal));
            if (ent is not null) SelectedOperatingEntity = ent;
        }
    }

    partial void OnSelectedSupplierChanged(SupplierItem? value)
    {
        if (!IsEdit && value is not null && !string.IsNullOrWhiteSpace(value.OperatingEntityId))
        {
            var ent = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, value.OperatingEntityId, StringComparison.Ordinal));
            if (ent is not null) SelectedOperatingEntity = ent;
        }
    }

    partial void OnTotalAmountTextChanged(string value) => RecalcFromTotal();
    partial void OnSelectedTaxRateChanged(decimal value) => RecalcFromTotal();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void RecalcFromTotal()
    {
        if (_syncingAmounts) return;
        if (!TryParseSignedDecimal(TotalAmountText, out var total)) return;

        var rateFactor = 1m + (SelectedTaxRate / 100m);
        var excl = rateFactor > 0m ? Math.Round(total / rateFactor, 2, MidpointRounding.AwayFromZero) : total;
        var tax = total - excl;
        _syncingAmounts = true;
        AmountExclTaxText = excl.ToString("0.00", CultureInfo.InvariantCulture);
        TaxAmountText = tax.ToString("0.00", CultureInfo.InvariantCulture);
        _syncingAmounts = false;
    }

    [RelayCommand]
    private async Task UploadAnnexAsync()
    {
        if (IsUploading) return;
        var paths = await _dialogs.PickImageFilesAsync($"选择{KindLabel}图片 / 扫描件");
        if (paths is null || paths.Count == 0) return;

        var scope = _isSupplier ? ClientConstants.SupplierInvoiceImageScope : ClientConstants.InvoiceImageScope;
        IsUploading = true;
        try
        {
            var keys = Attachments.Select(a => a.Key).ToList();
            foreach (var p in paths)
            {
                var k = await _apiClient.UploadScopedImageAsync(p, scope);
                if (!string.IsNullOrWhiteSpace(k)) keys.Add(k);
            }
            RebuildAttachments(keys);
        }
        catch (Exception ex) { ErrorMessage = $"上传失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsUploading = false; }
    }

    [RelayCommand]
    private Task PreviewAnnexAsync(VoucherAnnexItemVm? annex)
        => annex is null ? Task.CompletedTask : _dialogs.ShowAttachmentsAsync($"{KindLabel}凭证预览", annex.AllKeys, annex.Index);

    [RelayCommand]
    private void RemoveAnnex(VoucherAnnexItemVm? annex)
    {
        if (annex is null) return;
        RebuildAttachments(Attachments.Where(a => !string.Equals(a.Key, annex.Key, StringComparison.Ordinal)).Select(a => a.Key));
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        if (_isSupplier && SelectedSupplier is null) { ErrorMessage = "请选择供应商。"; return; }
        if (!_isSupplier && SelectedCustomer is null) { ErrorMessage = "请选择客户。"; return; }
        if (string.IsNullOrWhiteSpace(InvoiceNumber)) { ErrorMessage = "请输入发票号码。"; return; }
        if (!BeijingTime.TryParseDate(InvoiceDateText?.Trim() ?? string.Empty, out var invDate))
        {
            ErrorMessage = "开票日期格式不正确，请使用 YYYY-MM-DD。";
            return;
        }
        if (!TryParseSignedDecimal(TotalAmountText, out var total) || total == 0m)
        {
            ErrorMessage = "价税合计不能为 0 且必须为有效金额（支持红字负发票）。";
            return;
        }
        if (!TryParseSignedDecimal(AmountExclTaxText, out var excl)
            || !TryParseSignedDecimal(TaxAmountText, out var tax))
        {
            ErrorMessage = "不含税金额与税额必须为有效数字。";
            return;
        }

        var dateStr = invDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var codes = (RelatedCodesText ?? string.Empty)
            .Split([',', '，', ';', '；', '\n', '\r', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var annex = Attachments.Select(a => a.Key).ToList();

        IsSaving = true;
        try
        {
            if (_isSupplier)
            {
                var req = new SupplierInvoiceSaveRequest
                {
                    Id = _editingId,
                    Version = _editingVersion,
                    IdempotencyKey = _idempotencyKey,
                    SupplierId = SelectedSupplier!.Id,
                    OperatingEntityId = SelectedOperatingEntity?.Id,
                    InvoiceNumber = InvoiceNumber.Trim(),
                    InvoiceDate = dateStr,
                    TaxRate = SelectedTaxRate,
                    AmountExcludingTax = excl,
                    TaxAmount = tax,
                    TotalAmount = total,
                    Annex = annex,
                    RelatedCodes = codes,
                    Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
                };
                if (IsEdit) await _apiClient.UpdateSupplierInvoiceAsync(req);
                else await _apiClient.AddSupplierInvoiceAsync(req);
            }
            else
            {
                var req = new CustomerInvoiceSaveRequest
                {
                    Id = _editingId,
                    Version = _editingVersion,
                    IdempotencyKey = _idempotencyKey,
                    CustomerId = SelectedCustomer!.Id,
                    OperatingEntityId = SelectedOperatingEntity?.Id,
                    InvoiceNumber = InvoiceNumber.Trim(),
                    InvoiceDate = dateStr,
                    TaxRate = SelectedTaxRate,
                    AmountExcludingTax = excl,
                    TaxAmount = tax,
                    TotalAmount = total,
                    Annex = annex,
                    RelatedCodes = codes,
                    Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
                };
                if (IsEdit) await _apiClient.UpdateCustomerInvoiceAsync(req);
                else await _apiClient.AddCustomerInvoiceAsync(req);
            }
            RequestClose?.Invoke(true);
        }
        catch (ApiBusinessException ex)
        {
            ErrorMessage = ex.Code == 409 ? "发票版本冲突（已被他人修改），请关闭刷新重进。" : ApiErrorFormatter.Format(ex);
        }
        catch (Exception ex) { ErrorMessage = $"保存失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() { if (!IsSaving) RequestClose?.Invoke(false); }

    private void RebuildAttachments(IEnumerable<string>? keys)
    {
        var list = (keys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        Attachments.Clear();
        for (var i = 0; i < list.Count; i++)
        {
            var fn = Path.GetFileName(list[i].Split('?', '#')[0]);
            Attachments.Add(new VoucherAnnexItemVm(i, list[i], string.IsNullOrWhiteSpace(fn) ? $"发票{i + 1}" : fn, list, InvoiceNumber));
        }
        OnPropertyChanged(nameof(AnnexSummaryText));
    }

    private static bool TryParseSignedDecimal(string? text, out decimal result)
    {
        result = 0m;
        var t = (text ?? string.Empty).Trim();
        return !string.IsNullOrEmpty(t)
               && decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result);
    }
}
