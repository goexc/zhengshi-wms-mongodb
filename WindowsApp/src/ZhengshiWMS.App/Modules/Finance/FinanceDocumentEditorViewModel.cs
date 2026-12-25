using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Finance;

public enum FinanceDocumentKind
{
    Acceptance,
    CustomerInvoice,
    SupplierInvoice
}

public sealed record PartnerSelectOption(string Id, string Name, string Code, string DefaultOperatingEntityId)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(Code) ? Name : $"{Name}（{Code}）";
}

/// <summary>
/// 统一承兑 / 销售开票 / 进项发票登记与编辑弹窗 ViewModel。
/// 内置整数分税额试算、日期自然日校验、乐观锁 version 与 IdempotentWriteCoordinator 防重锁定。
/// </summary>
public sealed partial class FinanceDocumentEditorViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly IdempotentWriteCoordinator _submitCoordinator;
    private bool _suppressAutoTaxCalc;

    public FinanceDocumentKind Kind { get; }
    public string? EditingId { get; }
    public long EditingVersion { get; }
    public bool IsEditMode => !string.IsNullOrWhiteSpace(EditingId);

    public bool IsAcceptance => Kind == FinanceDocumentKind.Acceptance;
    public bool IsInvoice => Kind is FinanceDocumentKind.CustomerInvoice or FinanceDocumentKind.SupplierInvoice;
    public bool IsSupplierInvoice => Kind == FinanceDocumentKind.SupplierInvoice;

    public string WindowTitle => (Kind, IsEditMode) switch
    {
        (FinanceDocumentKind.Acceptance, false) => "登记客户承兑",
        (FinanceDocumentKind.Acceptance, true) => "编辑客户承兑",
        (FinanceDocumentKind.CustomerInvoice, false) => "登记销售开票记录",
        (FinanceDocumentKind.CustomerInvoice, true) => "编辑销售开票记录",
        (FinanceDocumentKind.SupplierInvoice, false) => "登记进项发票记录",
        _ => "编辑进项发票记录"
    };

    public string PartnerFieldLabel => IsSupplierInvoice ? "供应商 *" : "客户 *";
    public string NumberFieldLabel => IsAcceptance ? "票据号码 *" : "发票号码 *";
    public string RelatedCodesLabel => IsSupplierInvoice
        ? "关联入库单号（选填，逗号/换行分隔；有效发票将自动锁定关联入库单）"
        : "关联出库单号（选填，逗号/换行分隔；有效发票将自动锁定关联出库单）";
    public int MaxRemarkLength => IsSupplierInvoice ? 500 : 1000;
    public string AttachmentScope => Kind switch
    {
        FinanceDocumentKind.Acceptance => ClientConstants.AcceptanceImageScope,
        FinanceDocumentKind.CustomerInvoice => ClientConstants.InvoiceImageScope,
        _ => ClientConstants.SupplierInvoiceImageScope
    };

    public IReadOnlyList<decimal> CommonTaxRates => FinanceDocumentStatuses.CommonTaxRates;
    public ObservableCollection<PartnerSelectOption> PartnerOptions { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<AttachmentItemModel> Attachments { get; } = [];

    [ObservableProperty] private string _selectedPartnerId = string.Empty;
    [ObservableProperty] private string _selectedOperatingEntityId = string.Empty;
    [ObservableProperty] private string _documentNumber = string.Empty;

    // 承兑专属
    [ObservableProperty] private string _acceptanceAmountText = string.Empty;
    [ObservableProperty] private string _receivedDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _issueDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _dueDateText = BeijingTime.FormatDate(BeijingTime.Today);

    // 发票专属
    [ObservableProperty] private string _invoiceDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _taxRateText = "13";
    [ObservableProperty] private string _amountExclTaxText = string.Empty;
    [ObservableProperty] private string _taxAmountText = "0.00";
    [ObservableProperty] private string _totalAmountDisplay = "¥0.00";
    [ObservableProperty] private string _relatedCodesText = string.Empty;

    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isUncertainLocked;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public bool CanEditPartner => !IsEditMode && CanEditFields;
    public bool CanEditFields => !IsBusy && !IsUncertainLocked;
    public string SubmitButtonText => IsUncertainLocked ? "重试确认（沿用原防重凭证）" : (IsEditMode ? "保存修改" : "确认登记");

    private readonly string _initialPartnerName;
    private readonly string _initialEntityId;
    private readonly string _initialEntityName;
    private readonly string _initialEntityShortName;

    public event Action? Saved;

    public FinanceDocumentEditorViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        FinanceDocumentKind kind,
        CustomerAcceptanceItem? editingAcceptance = null,
        CustomerInvoiceItem? editingCustomerInvoice = null,
        SupplierInvoiceItem? editingSupplierInvoice = null,
        string? defaultPartnerId = null)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Kind = kind;

        var prefix = kind switch
        {
            FinanceDocumentKind.Acceptance => "acceptance",
            FinanceDocumentKind.CustomerInvoice => "invoice",
            _ => "supplier-invoice"
        };
        _submitCoordinator = new IdempotentWriteCoordinator(prefix);

        _initialPartnerName = string.Empty;
        _initialEntityId = string.Empty;
        _initialEntityName = string.Empty;
        _initialEntityShortName = string.Empty;

        if (kind == FinanceDocumentKind.Acceptance && editingAcceptance is not null)
        {
            EditingId = editingAcceptance.Id;
            EditingVersion = editingAcceptance.Version;
            _selectedPartnerId = editingAcceptance.CustomerId;
            _initialPartnerName = editingAcceptance.CustomerName;
            _initialEntityId = editingAcceptance.OperatingEntityId;
            _initialEntityName = editingAcceptance.OperatingEntityName;
            _initialEntityShortName = editingAcceptance.OperatingEntityShortName;
            _documentNumber = editingAcceptance.BillNumber;
            _acceptanceAmountText = MoneyPrecision.RoundMoney(editingAcceptance.Amount).ToString("0.00", CultureInfo.InvariantCulture);
            _receivedDateText = editingAcceptance.ReceivedDate > 0 ? BeijingTime.FormatDate(editingAcceptance.ReceivedDate) : string.Empty;
            _issueDateText = editingAcceptance.IssueDate > 0 ? BeijingTime.FormatDate(editingAcceptance.IssueDate) : string.Empty;
            _dueDateText = editingAcceptance.DueDate > 0 ? BeijingTime.FormatDate(editingAcceptance.DueDate) : string.Empty;
            _remark = editingAcceptance.Remark;
            foreach (var r in editingAcceptance.Annex)
            {
                if (!string.IsNullOrWhiteSpace(r)) Attachments.Add(AttachmentItemModel.FromReference(r));
            }
        }
        else if (kind == FinanceDocumentKind.CustomerInvoice && editingCustomerInvoice is not null)
        {
            _suppressAutoTaxCalc = true;
            EditingId = editingCustomerInvoice.Id;
            EditingVersion = editingCustomerInvoice.Version;
            _selectedPartnerId = editingCustomerInvoice.CustomerId;
            _initialPartnerName = editingCustomerInvoice.CustomerName;
            _initialEntityId = editingCustomerInvoice.OperatingEntityId;
            _initialEntityName = editingCustomerInvoice.OperatingEntityName;
            _initialEntityShortName = editingCustomerInvoice.OperatingEntityShortName;
            _documentNumber = editingCustomerInvoice.InvoiceNumber;
            _invoiceDateText = editingCustomerInvoice.InvoiceDate > 0 ? BeijingTime.FormatDate(editingCustomerInvoice.InvoiceDate) : string.Empty;
            _taxRateText = editingCustomerInvoice.TaxRate.ToString("0.##", CultureInfo.InvariantCulture);
            _amountExclTaxText = MoneyPrecision.RoundMoney(editingCustomerInvoice.AmountExcludingTax).ToString("0.00", CultureInfo.InvariantCulture);
            _taxAmountText = MoneyPrecision.RoundMoney(editingCustomerInvoice.TaxAmount).ToString("0.00", CultureInfo.InvariantCulture);
            _relatedCodesText = string.Join(", ", editingCustomerInvoice.RelatedCodes);
            _remark = editingCustomerInvoice.Remark;
            foreach (var r in editingCustomerInvoice.Annex)
            {
                if (!string.IsNullOrWhiteSpace(r)) Attachments.Add(AttachmentItemModel.FromReference(r));
            }
            _suppressAutoTaxCalc = false;
            RefreshTotalDisplay();
        }
        else if (kind == FinanceDocumentKind.SupplierInvoice && editingSupplierInvoice is not null)
        {
            _suppressAutoTaxCalc = true;
            EditingId = editingSupplierInvoice.Id;
            EditingVersion = editingSupplierInvoice.Version;
            _selectedPartnerId = editingSupplierInvoice.SupplierId;
            _initialPartnerName = editingSupplierInvoice.SupplierName;
            _initialEntityId = editingSupplierInvoice.OperatingEntityId;
            _initialEntityName = editingSupplierInvoice.OperatingEntityName;
            _initialEntityShortName = editingSupplierInvoice.OperatingEntityShortName;
            _documentNumber = editingSupplierInvoice.InvoiceNumber;
            _invoiceDateText = editingSupplierInvoice.InvoiceDate > 0 ? BeijingTime.FormatDate(editingSupplierInvoice.InvoiceDate) : string.Empty;
            _taxRateText = editingSupplierInvoice.TaxRate.ToString("0.##", CultureInfo.InvariantCulture);
            _amountExclTaxText = MoneyPrecision.RoundMoney(editingSupplierInvoice.AmountExcludingTax).ToString("0.00", CultureInfo.InvariantCulture);
            _taxAmountText = MoneyPrecision.RoundMoney(editingSupplierInvoice.TaxAmount).ToString("0.00", CultureInfo.InvariantCulture);
            _relatedCodesText = string.Join(", ", editingSupplierInvoice.RelatedCodes);
            _remark = editingSupplierInvoice.Remark;
            foreach (var r in editingSupplierInvoice.Annex)
            {
                if (!string.IsNullOrWhiteSpace(r)) Attachments.Add(AttachmentItemModel.FromReference(r));
            }
            _suppressAutoTaxCalc = false;
            RefreshTotalDisplay();
        }
        else if (!string.IsNullOrWhiteSpace(defaultPartnerId))
        {
            _selectedPartnerId = defaultPartnerId.Trim();
        }

        _selectedOperatingEntityId = _initialEntityId;
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditFields));
        OnPropertyChanged(nameof(CanEditPartner));
    }

    partial void OnIsUncertainLockedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditFields));
        OnPropertyChanged(nameof(CanEditPartner));
        OnPropertyChanged(nameof(SubmitButtonText));
    }

    partial void OnSelectedPartnerIdChanged(string value)
    {
        if (IsEditMode || string.IsNullOrWhiteSpace(value)) return;
        var matched = PartnerOptions.FirstOrDefault(p => string.Equals(p.Id, value, StringComparison.Ordinal));
        if (matched is not null && !string.IsNullOrWhiteSpace(matched.DefaultOperatingEntityId)
            && OperatingEntities.Any(e => string.Equals(e.Id, matched.DefaultOperatingEntityId, StringComparison.Ordinal)))
        {
            SelectedOperatingEntityId = matched.DefaultOperatingEntityId;
        }
    }

    partial void OnAmountExclTaxTextChanged(string value)
    {
        if (!_suppressAutoTaxCalc)
        {
            AutoCalculateTaxFromInputs();
        }
    }

    partial void OnTaxRateTextChanged(string value)
    {
        if (!_suppressAutoTaxCalc)
        {
            AutoCalculateTaxFromInputs();
        }
    }

    partial void OnTaxAmountTextChanged(string value) => RefreshTotalDisplay();

    [RelayCommand]
    private void SelectTaxRatePreset(object? rateObj)
    {
        if (!CanEditFields || rateObj is null) return;
        TaxRateText = Convert.ToDecimal(rateObj, CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    public void RecalculateTaxByRate()
    {
        if (!CanEditFields) return;
        AutoCalculateTaxFromInputs();
    }

    private void AutoCalculateTaxFromInputs()
    {
        if (TryParseDecimal(AmountExclTaxText, out var net)
            && net >= 0m
            && net <= FinanceDomainHelper.MaxFinanceDocumentAmount
            && TryParseDecimal(TaxRateText, out var rate)
            && rate >= 0m
            && rate <= 100m)
        {
            var tax = FinanceDomainHelper.ComputeInvoiceTax(net, rate);
            _suppressAutoTaxCalc = true;
            TaxAmountText = tax.ToString("0.00", CultureInfo.InvariantCulture);
            _suppressAutoTaxCalc = false;
        }
        RefreshTotalDisplay();
    }

    private void RefreshTotalDisplay()
    {
        var netOk = TryParseDecimal(AmountExclTaxText, out var net);
        var taxOk = TryParseDecimal(TaxAmountText, out var tax);
        if ((netOk && Math.Abs(net) > FinanceDomainHelper.MaxFinanceDocumentAmount)
            || (taxOk && Math.Abs(tax) > FinanceDomainHelper.MaxFinanceDocumentAmount))
        {
            TotalAmountDisplay = "超出金额上限";
            return;
        }
        var safeNet = netOk ? net : 0m;
        var safeTax = taxOk ? tax : 0m;
        if (Math.Abs(safeNet + safeTax) > FinanceDomainHelper.MaxFinanceDocumentAmount * 2m)
        {
            TotalAmountDisplay = "超出金额上限";
            return;
        }
        TotalAmountDisplay = FinanceDomainHelper.FormatMoney2(FinanceDomainHelper.ComputeInvoiceTotal(safeNet, safeTax));
    }

    public async Task InitializeAsync()
    {
        var desiredPartnerId = SelectedPartnerId;
        var desiredEntityId = SelectedOperatingEntityId;
        IsBusy = true;
        try
        {
            var entitiesTask = _apiClient.GetOperatingEntityOptionsAsync("active");
            if (IsSupplierInvoice)
            {
                var suppliers = await _apiClient.GetSuppliersAsync();
                PartnerOptions.Clear();
                foreach (var s in suppliers)
                {
                    PartnerOptions.Add(new PartnerSelectOption(s.Id, s.Name, s.Code, s.OperatingEntityId));
                }
            }
            else
            {
                var customers = await _apiClient.GetCustomersAsync();
                PartnerOptions.Clear();
                foreach (var c in customers)
                {
                    PartnerOptions.Add(new PartnerSelectOption(c.Id, c.Name, c.Code, c.OperatingEntityId));
                }
            }

            if (!string.IsNullOrWhiteSpace(desiredPartnerId)
                && PartnerOptions.All(p => !string.Equals(p.Id, desiredPartnerId, StringComparison.Ordinal)))
            {
                PartnerOptions.Insert(0, new PartnerSelectOption(desiredPartnerId, string.IsNullOrWhiteSpace(_initialPartnerName) ? desiredPartnerId : _initialPartnerName, string.Empty, _initialEntityId));
            }
            if (!string.IsNullOrWhiteSpace(desiredPartnerId))
            {
                SelectedPartnerId = desiredPartnerId;
            }

            var entities = await entitiesTask;
            OperatingEntities.Clear();
            OperatingEntities.Add(new OperatingEntityOption { Id = string.Empty, Name = "不指定（跟随伙伴/系统默认主体）" });
            foreach (var e in entities)
            {
                OperatingEntities.Add(e);
            }

            if (IsEditMode && !string.IsNullOrWhiteSpace(_initialEntityId)
                && OperatingEntities.All(e => !string.Equals(e.Id, _initialEntityId, StringComparison.Ordinal)))
            {
                OperatingEntities.Add(new OperatingEntityOption
                {
                    Id = _initialEntityId,
                    Name = string.IsNullOrWhiteSpace(_initialEntityName) ? _initialEntityId : _initialEntityName,
                    ShortName = _initialEntityShortName,
                    Status = "disabled"
                });
            }

            if (!string.IsNullOrWhiteSpace(desiredEntityId)
                && OperatingEntities.Any(e => string.Equals(e.Id, desiredEntityId, StringComparison.Ordinal)))
            {
                SelectedOperatingEntityId = desiredEntityId;
            }
            else if (!IsEditMode)
            {
                var partnerMatch = PartnerOptions.FirstOrDefault(p => string.Equals(p.Id, SelectedPartnerId, StringComparison.Ordinal));
                if (partnerMatch is not null && !string.IsNullOrWhiteSpace(partnerMatch.DefaultOperatingEntityId)
                    && OperatingEntities.Any(e => string.Equals(e.Id, partnerMatch.DefaultOperatingEntityId, StringComparison.Ordinal)))
                {
                    SelectedOperatingEntityId = partnerMatch.DefaultOperatingEntityId;
                }
                else
                {
                    var def = entities.FirstOrDefault(e => e.IsDefault) ?? entities.FirstOrDefault();
                    if (def is not null) SelectedOperatingEntityId = def.Id;
                }
            }
            else
            {
                SelectedOperatingEntityId = _initialEntityId;
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载基础选项失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UploadAttachmentsAsync()
    {
        if (!CanEditFields) return;
        var files = _dialogs.PickAttachmentFiles("选择财务凭证附件（图片/PDF/OFD/Word/Excel，最多 10 个）");
        if (files is null || files.Count == 0) return;
        await UploadFilesAsync(files);
    }

    public async Task UploadFilesAsync(IReadOnlyList<string> filePaths)
    {
        if (!CanEditFields) return;
        var remaining = FinanceDomainHelper.MaxAttachmentsPerGroup - Attachments.Count;
        if (remaining <= 0)
        {
            ErrorMessage = $"最多上传 {FinanceDomainHelper.MaxAttachmentsPerGroup} 个凭证附件。";
            return;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            foreach (var file in filePaths.Take(remaining))
            {
                var url = await _apiClient.UploadScopedImageAsync(file, AttachmentScope);
                if (!Attachments.Any(x => string.Equals(x.Reference, url, StringComparison.Ordinal)))
                {
                    Attachments.Add(AttachmentItemModel.FromReference(url));
                }
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"附件上传失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void RemoveAttachment(AttachmentItemModel? item)
    {
        if (item is null || !CanEditFields) return;
        Attachments.Remove(item);
    }

    [RelayCommand]
    private async Task PreviewAttachmentAsync(AttachmentItemModel? item)
    {
        if (item is null) return;
        await _dialogs.OpenAttachmentAsync(item.Reference, Attachments.Select(x => x.Reference).ToList());
    }

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(SelectedPartnerId))
        {
            return IsSupplierInvoice ? "请选择供应商。" : "请选择客户。";
        }
        var num = (DocumentNumber ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(num) || num.Length > 100)
        {
            return IsAcceptance ? "请输入有效的票据号码（不超过 100 字）。" : "请输入有效的发票号码（不超过 100 字）。";
        }
        if ((Remark ?? string.Empty).Trim().Length > MaxRemarkLength)
        {
            return $"备注不能超过 {MaxRemarkLength} 个字符。";
        }

        if (IsAcceptance)
        {
            if (!TryParseDecimal(AcceptanceAmountText, out var amount) || amount <= 0m || amount > FinanceDomainHelper.MaxFinanceDocumentAmount || !FinanceDomainHelper.HasAtMostDecimals(amount, 2))
            {
                return $"票据金额必须大于 0、不超过 {FinanceDomainHelper.MaxFinanceDocumentAmount:N2} 且最多 2 位小数。";
            }
            return FinanceDomainHelper.ValidateAcceptanceDates(IssueDateText, ReceivedDateText, DueDateText);
        }

        if (!BeijingTime.TryParseDate(InvoiceDateText, out _))
        {
            return "请输入有效的开票日期（YYYY-MM-DD）。";
        }
        if (!TryParseDecimal(AmountExclTaxText, out var net) || !TryParseDecimal(TaxRateText, out var rate) || !TryParseDecimal(TaxAmountText, out var tax))
        {
            return "请输入有效的不含税金额、税率与税额数字。";
        }
        return FinanceDomainHelper.ValidateInvoiceAmounts(net, rate, tax, out _);
    }

    [RelayCommand]
    public async Task SubmitAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;

        var err = Validate();
        if (!string.IsNullOrEmpty(err))
        {
            ErrorMessage = err;
            return;
        }

        IsBusy = true;
        try
        {
            var annex = Attachments.Select(x => x.Reference).ToList();
            var entityId = string.IsNullOrWhiteSpace(SelectedOperatingEntityId) ? null : SelectedOperatingEntityId.Trim();
            var remarkTrim = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim();

            var result = await _submitCoordinator.ExecuteAsync<bool>(async (idempotencyKey, ct) =>
            {
                if (IsAcceptance)
                {
                    if (!TryParseDecimal(AcceptanceAmountText, out var parsedAmount))
                    {
                        throw new InvalidOperationException("票据金额格式无效。");
                    }
                    var amount = MoneyPrecision.RoundMoney(parsedAmount);
                    var req = new CustomerAcceptanceSaveRequest
                    {
                        Id = IsEditMode ? EditingId : null,
                        Version = IsEditMode ? EditingVersion : null,
                        IdempotencyKey = IsEditMode ? null : idempotencyKey,
                        CustomerId = SelectedPartnerId.Trim(),
                        OperatingEntityId = entityId,
                        BillNumber = DocumentNumber.Trim(),
                        Amount = amount,
                        ReceivedDate = ReceivedDateText.Trim(),
                        IssueDate = IssueDateText.Trim(),
                        DueDate = DueDateText.Trim(),
                        Annex = annex,
                        Remark = remarkTrim
                    };
                    if (IsEditMode)
                        await _apiClient.UpdateCustomerAcceptanceAsync(req, ct);
                    else
                        await _apiClient.AddCustomerAcceptanceAsync(req, ct);
                }
                else
                {
                    if (!TryParseDecimal(AmountExclTaxText, out var parsedNet)
                        || !TryParseDecimal(TaxRateText, out var rate)
                        || !TryParseDecimal(TaxAmountText, out var parsedTax))
                    {
                        throw new InvalidOperationException("发票金额或税率格式无效。");
                    }
                    var net = MoneyPrecision.RoundMoney(parsedNet);
                    var tax = MoneyPrecision.RoundMoney(parsedTax);
                    var total = FinanceDomainHelper.ComputeInvoiceTotal(net, tax);
                    var relatedCodes = FinanceDomainHelper.ParseRelatedCodes(RelatedCodesText);

                    if (Kind == FinanceDocumentKind.CustomerInvoice)
                    {
                        var req = new CustomerInvoiceSaveRequest
                        {
                            Id = IsEditMode ? EditingId : null,
                            Version = IsEditMode ? EditingVersion : null,
                            IdempotencyKey = IsEditMode ? null : idempotencyKey,
                            CustomerId = SelectedPartnerId.Trim(),
                            OperatingEntityId = entityId,
                            InvoiceNumber = DocumentNumber.Trim(),
                            InvoiceDate = InvoiceDateText.Trim(),
                            TaxRate = rate,
                            AmountExcludingTax = net,
                            TaxAmount = tax,
                            TotalAmount = total,
                            Annex = annex,
                            RelatedCodes = relatedCodes,
                            Remark = remarkTrim
                        };
                        if (IsEditMode)
                            await _apiClient.UpdateCustomerInvoiceAsync(req, ct);
                        else
                            await _apiClient.AddCustomerInvoiceAsync(req, ct);
                    }
                    else
                    {
                        var req = new SupplierInvoiceSaveRequest
                        {
                            Id = IsEditMode ? EditingId : null,
                            Version = IsEditMode ? EditingVersion : null,
                            IdempotencyKey = IsEditMode ? null : idempotencyKey,
                            SupplierId = SelectedPartnerId.Trim(),
                            OperatingEntityId = entityId,
                            InvoiceNumber = DocumentNumber.Trim(),
                            InvoiceDate = InvoiceDateText.Trim(),
                            TaxRate = rate,
                            AmountExcludingTax = net,
                            TaxAmount = tax,
                            TotalAmount = total,
                            Annex = annex,
                            RelatedCodes = relatedCodes,
                            Remark = remarkTrim
                        };
                        if (IsEditMode)
                            await _apiClient.UpdateSupplierInvoiceAsync(req, ct);
                        else
                            await _apiClient.AddSupplierInvoiceAsync(req, ct);
                    }
                }
                return true;
            });

            if (result.Outcome == IdempotentSubmitOutcome.Succeeded)
            {
                IsUncertainLocked = false;
                Saved?.Invoke();
            }
            else if (result.Outcome == IdempotentSubmitOutcome.UncertainLocked)
            {
                IsUncertainLocked = true;
                ErrorMessage = result.ErrorMessage ?? "提交结果未确认，请点击「重试确认」沿用原防重凭证核验。";
            }
            else
            {
                IsUncertainLocked = false;
                ErrorMessage = result.ErrorMessage ?? "保存失败。";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static bool TryParseDecimal(string? text, out decimal value)
        => MoneyPrecision.TryParseStrictDecimal(text, out value, allowNegative: false);
}
