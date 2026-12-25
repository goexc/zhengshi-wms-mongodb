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

namespace ZhengshiWMS.App.Modules.Partners;

public sealed record TransactionTypeOption(string Code, string Label, string? DefaultDirection);

public sealed class PartnerTransactionRowVm
{
    public string Id { get; }
    public string Code { get; }
    public string TypeLabel { get; }
    public string DirectionLabel { get; }
    public bool IsDecrease { get; }
    public string DateText { get; }
    public string SignedAmountText { get; }
    public string SourceLabel { get; }
    public string SourceCode { get; }
    public string StatusLabel { get; }
    public string Remark { get; }
    public string CreatorName { get; }
    public string CreatedAtText { get; }
    public IReadOnlyList<string> AnnexList { get; }
    public bool HasAnnex => AnnexList.Count > 0;
    public string AnnexButtonText => AnnexList.Count > 0 ? $"查看({AnnexList.Count})" : "-";
    public bool IsAcceptanceSource { get; }

    public PartnerTransactionRowVm(CustomerTransactionItem item)
    {
        Id = item.Id;
        Code = string.IsNullOrWhiteSpace(item.SourceCode) ? item.Id : item.SourceCode;
        TypeLabel = CustomerTransactionTypes.Label(item.TransactionType, item.Type);
        var legacyType = (item.Type ?? string.Empty).Trim();
        IsDecrease = string.Equals(item.Direction, CustomerTransactionTypes.DirectionDecrease, StringComparison.Ordinal)
                     || string.Equals(item.TransactionType, CustomerTransactionTypes.Payment, StringComparison.Ordinal)
                     || string.Equals(item.TransactionType, CustomerTransactionTypes.ReturnCredit, StringComparison.Ordinal)
                     || legacyType is "回款" or "退货" or "退货冲减";
        DirectionLabel = IsDecrease ? "-应收" : "+应收";
        DateText = BeijingTime.FormatDate(item.Time);
        SignedAmountText = $"{(IsDecrease ? "-" : "+")}{FinanceDomainHelper.FormatMoney4(Math.Abs(item.Amount))}";
        SourceLabel = FinanceDomainHelper.CustomerTransactionSourceLabel(item.SourceType);
        SourceCode = string.IsNullOrWhiteSpace(item.SourceCode) ? "-" : item.SourceCode;
        StatusLabel = FinanceDomainHelper.TransactionStatusLabel(item.Status);
        Remark = item.Remark;
        CreatorName = "-";
        CreatedAtText = BeijingTime.FormatDateTime(item.Time);
        AnnexList = FinanceDomainHelper.SplitAnnexString(item.Annex);
        IsAcceptanceSource = string.Equals(item.SourceType, "customer_acceptance", StringComparison.OrdinalIgnoreCase);
    }

    public PartnerTransactionRowVm(PartnerTransactionItem item)
    {
        Id = item.Id;
        Code = string.IsNullOrWhiteSpace(item.Code) ? item.Id : item.Code;
        TypeLabel = PartnerTransactionTypes.Label(item.TransactionType, item.Type);
        IsDecrease = string.Equals(item.Direction, PartnerTransactionTypes.DirectionDecrease, StringComparison.Ordinal);
        DirectionLabel = IsDecrease ? "-应付" : "+应付";
        DateText = BeijingTime.FormatDate(item.Time);
        SignedAmountText = $"{(IsDecrease ? "-" : "+")}{FinanceDomainHelper.FormatMoney4(Math.Abs(item.Amount))}";
        SourceLabel = FinanceDomainHelper.PartnerTransactionSourceLabel(item.SourceType);
        SourceCode = string.IsNullOrWhiteSpace(item.SourceCode) ? "-" : item.SourceCode;
        StatusLabel = FinanceDomainHelper.TransactionStatusLabel(item.Status);
        Remark = item.Remark;
        CreatorName = string.IsNullOrWhiteSpace(item.CreatorName) ? "-" : item.CreatorName;
        CreatedAtText = BeijingTime.FormatDateTime(item.CreatedAt);
        AnnexList = FinanceDomainHelper.SplitAnnexString(item.Annex);
    }
}

/// <summary>
/// 往来伙伴财务流水台账与手工记账 ViewModel（统一承接客户、供应商、承运商三方流水）。
/// 严格接入 IdempotentWriteCoordinator：网络超时/5xx 保留原 idempotency_key 锁定表单供「重试确认」。
/// </summary>
public sealed partial class PartnerTransactionViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly IdempotentWriteCoordinator _submitCoordinator;

    public PartnerKind Kind { get; }
    public string PartnerId { get; }
    public string PartnerName { get; }
    public bool CanAddTransaction { get; }
    public bool HasDataChanged { get; private set; }

    public string WindowTitle => Kind switch
    {
        PartnerKind.Customer => $"客户往来财务流水 · {PartnerName}",
        PartnerKind.Supplier => $"供应商应付账款流水 · {PartnerName}",
        _ => $"承运商运费应付流水 · {PartnerName}"
    };

    public bool IsCustomer => Kind == PartnerKind.Customer;
    public bool IsSupplier => Kind == PartnerKind.Supplier;
    public bool IsCarrier => Kind == PartnerKind.Carrier;
    public bool IsPayablePartner => Kind is PartnerKind.Supplier or PartnerKind.Carrier;

    public string PrimaryBalanceTitle => Kind switch
    {
        PartnerKind.Customer => "当前应收账款",
        PartnerKind.Supplier => "当前应付余额",
        _ => "当前应付运费"
    };

    public string SecondaryBalanceTitle => Kind == PartnerKind.Customer ? "贷项余额" : "预付余额";

    public IReadOnlyList<TransactionTypeOption> TransactionTypeOptions { get; }
    public IReadOnlyList<TaxModeOption> DirectionOptions { get; } =
    [
        new(PartnerTransactionTypes.DirectionIncrease, "+增加应付（payable_increase）"),
        new(PartnerTransactionTypes.DirectionDecrease, "-减少应付（payable_decrease）")
    ];

    public ObservableCollection<PartnerTransactionRowVm> Rows { get; } = [];
    public ObservableCollection<AttachmentItemModel> FormAttachments { get; } = [];

    [ObservableProperty] private decimal _primaryBalance;
    [ObservableProperty] private decimal _secondaryBalance;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private int _page = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private bool _isAddPanelOpen;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _formError = string.Empty;
    [ObservableProperty] private bool _isUncertainLocked;

    // 记账表单字段
    [ObservableProperty] private string _txDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _selectedTransactionType = string.Empty;
    [ObservableProperty] private string _selectedDirection = PartnerTransactionTypes.DirectionIncrease;
    [ObservableProperty] private string _amountText = string.Empty;
    [ObservableProperty] private string _sourceCode = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;

    public string PrimaryBalanceText => FinanceDomainHelper.FormatMoney4(PrimaryBalance);
    public string SecondaryBalanceText => FinanceDomainHelper.FormatMoney4(SecondaryBalance);
    public bool HasSecondaryBalance => SecondaryBalance > 0m;
    public bool ShowDirectionSelector => IsPayablePartner && string.Equals(SelectedTransactionType, PartnerTransactionTypes.ManualAdjustment, StringComparison.Ordinal);
    public bool ShowSourceCodeField => IsPayablePartner;
    public string RemarkLabel => IsCustomer || ShowDirectionSelector ? "备注 *" : "备注（选填）";
    public string SubmitButtonText => IsUncertainLocked ? "重试确认（沿用原防重凭证）" : "确认记账";
    public bool CanEditFormFields => !IsSubmitting && !IsUncertainLocked;

    public PartnerTransactionViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        PartnerKind kind,
        string partnerId,
        string partnerName,
        decimal initialPrimaryBalance,
        decimal initialSecondaryBalance,
        bool canAddTransaction = true,
        string? initialPreset = null)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Kind = kind;
        PartnerId = partnerId;
        PartnerName = partnerName;
        CanAddTransaction = canAddTransaction;
        _primaryBalance = initialPrimaryBalance;
        _secondaryBalance = initialSecondaryBalance;

        var keyPrefix = kind switch
        {
            PartnerKind.Customer => $"manual:{partnerId}",
            PartnerKind.Supplier => $"partner:supplier:{partnerId}",
            _ => $"partner:carrier:{partnerId}"
        };
        _submitCoordinator = new IdempotentWriteCoordinator(keyPrefix);

        TransactionTypeOptions = kind switch
        {
            PartnerKind.Customer =>
            [
                new(CustomerTransactionTypes.Payment, "回款（-应收）", CustomerTransactionTypes.DirectionDecrease),
                new(CustomerTransactionTypes.ReturnCredit, "退货冲减（-应收）", CustomerTransactionTypes.DirectionDecrease)
            ],
            PartnerKind.Supplier =>
            [
                new(PartnerTransactionTypes.PurchaseAp, "采购应付（+应付）", PartnerTransactionTypes.DirectionIncrease),
                new(PartnerTransactionTypes.Payment, "付款结算（-应付）", PartnerTransactionTypes.DirectionDecrease),
                new(PartnerTransactionTypes.ReturnDebit, "退货/扣款冲减（-应付）", PartnerTransactionTypes.DirectionDecrease),
                new(PartnerTransactionTypes.OpeningAp, "期初应付（+应付）", PartnerTransactionTypes.DirectionIncrease),
                new(PartnerTransactionTypes.ManualAdjustment, "手工调账（自选方向）", null)
            ],
            _ =>
            [
                new(PartnerTransactionTypes.FreightAp, "运费应付（+应付）", PartnerTransactionTypes.DirectionIncrease),
                new(PartnerTransactionTypes.Payment, "付款结算（-应付）", PartnerTransactionTypes.DirectionDecrease),
                new(PartnerTransactionTypes.ReturnDebit, "扣款冲减（-应付）", PartnerTransactionTypes.DirectionDecrease),
                new(PartnerTransactionTypes.OpeningAp, "期初应付（+应付）", PartnerTransactionTypes.DirectionIncrease),
                new(PartnerTransactionTypes.ManualAdjustment, "手工调账（自选方向）", null)
            ]
        };

        SelectedTransactionType = TransactionTypeOptions[0].Code;

        if (canAddTransaction && !string.IsNullOrWhiteSpace(initialPreset))
        {
            OpenAddPreset(initialPreset);
        }
    }

    partial void OnPrimaryBalanceChanged(decimal value) => OnPropertyChanged(nameof(PrimaryBalanceText));

    partial void OnSecondaryBalanceChanged(decimal value)
    {
        OnPropertyChanged(nameof(SecondaryBalanceText));
        OnPropertyChanged(nameof(HasSecondaryBalance));
    }

    partial void OnSelectedTransactionTypeChanged(string value)
    {
        OnPropertyChanged(nameof(ShowDirectionSelector));
        OnPropertyChanged(nameof(RemarkLabel));
    }

    partial void OnIsSubmittingChanged(bool value) => OnPropertyChanged(nameof(CanEditFormFields));

    partial void OnIsUncertainLockedChanged(bool value)
    {
        OnPropertyChanged(nameof(SubmitButtonText));
        OnPropertyChanged(nameof(CanEditFormFields));
    }

    public async Task InitializeAsync()
    {
        await LoadPageAsync();
    }

    [RelayCommand]
    public async Task LoadPageAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            Rows.Clear();
            if (Kind == PartnerKind.Customer)
            {
                var data = await _apiClient.GetCustomerTransactionsAsync(PartnerId, Page, PageSize);
                TotalCount = data.Total;
                foreach (var item in data.List)
                {
                    Rows.Add(new PartnerTransactionRowVm(item));
                }
            }
            else if (Kind == PartnerKind.Supplier)
            {
                var data = await _apiClient.GetSupplierTransactionsAsync(PartnerId, Page, PageSize);
                TotalCount = data.Total;
                PrimaryBalance = data.PayableBalance;
                SecondaryBalance = data.PrepaidBalance;
                foreach (var item in data.List)
                {
                    Rows.Add(new PartnerTransactionRowVm(item));
                }
            }
            else
            {
                var data = await _apiClient.GetCarrierTransactionsAsync(PartnerId, Page, PageSize);
                TotalCount = data.Total;
                PrimaryBalance = data.PayableBalance;
                SecondaryBalance = data.PrepaidBalance;
                foreach (var item in data.List)
                {
                    Rows.Add(new PartnerTransactionRowVm(item));
                }
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载财务流水失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public void OpenAddPreset(string? preset)
    {
        if (!CanAddTransaction || IsUncertainLocked) return;
        ResetFormState();
        var p = (preset ?? string.Empty).Trim().ToLowerInvariant();
        if (Kind == PartnerKind.Customer)
        {
            SelectedTransactionType = p == "return_credit"
                ? CustomerTransactionTypes.ReturnCredit
                : CustomerTransactionTypes.Payment;
        }
        else
        {
            SelectedTransactionType = p == "payment"
                ? PartnerTransactionTypes.Payment
                : (Kind == PartnerKind.Supplier ? PartnerTransactionTypes.PurchaseAp : PartnerTransactionTypes.FreightAp);
        }
        IsAddPanelOpen = true;
    }

    [RelayCommand]
    private void CancelAddPanel()
    {
        if (IsUncertainLocked)
        {
            _dialogs.ShowWarning("请先确认提交结果", "当前记账请求已发出但未收到响应，为防止重复记账已锁定表单。请点击「重试确认」沿用原防重凭证核验。");
            return;
        }
        IsAddPanelOpen = false;
        FormError = string.Empty;
    }

    private void ResetFormState()
    {
        _submitCoordinator.ResetSession();
        IsUncertainLocked = false;
        FormError = string.Empty;
        TxDateText = BeijingTime.FormatDate(BeijingTime.Today);
        AmountText = string.Empty;
        SourceCode = string.Empty;
        Remark = string.Empty;
        SelectedDirection = PartnerTransactionTypes.DirectionIncrease;
        FormAttachments.Clear();
    }

    [RelayCommand]
    private async Task UploadAttachmentsAsync()
    {
        if (!CanEditFormFields) return;
        var files = _dialogs.PickImageFiles("选择凭证图片（最多 10 张）");
        if (files is null || files.Count == 0) return;
        await UploadFilesAsync(files);
    }

    public async Task UploadFilesAsync(IReadOnlyList<string> filePaths)
    {
        if (!CanEditFormFields) return;
        var remaining = FinanceDomainHelper.MaxAttachmentsPerGroup - FormAttachments.Count;
        if (remaining <= 0)
        {
            FormError = $"最多上传 {FinanceDomainHelper.MaxAttachmentsPerGroup} 张附件。";
            return;
        }

        IsSubmitting = true;
        FormError = string.Empty;
        try
        {
            foreach (var file in filePaths.Take(remaining))
            {
                var url = await _apiClient.UploadScopedImageAsync(file, string.Empty);
                if (!FormAttachments.Any(x => string.Equals(x.Reference, url, StringComparison.Ordinal)))
                {
                    FormAttachments.Add(AttachmentItemModel.FromReference(url));
                }
            }
        }
        catch (Exception ex)
        {
            FormError = $"附件上传失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private void RemoveAttachment(AttachmentItemModel? item)
    {
        if (item is null || !CanEditFormFields) return;
        FormAttachments.Remove(item);
    }

    [RelayCommand]
    private async Task PreviewAttachmentAsync(AttachmentItemModel? item)
    {
        if (item is null) return;
        await _dialogs.OpenAttachmentAsync(item.Reference, FormAttachments.Select(x => x.Reference).ToList());
    }

    [RelayCommand]
    private async Task ViewRowAttachmentsAsync(PartnerTransactionRowVm? row)
    {
        if (row is null || !row.HasAnnex) return;
        await _dialogs.OpenAttachmentAsync(row.AnnexList[0], row.AnnexList);
    }

    public string? ValidateForm(out long unixTime, out decimal amount)
    {
        unixTime = 0;
        amount = 0m;

        if (!BeijingTime.TryParseDate(TxDateText, out var parsedDate))
        {
            return "请输入有效的交易日期（YYYY-MM-DD）。";
        }
        unixTime = BeijingTime.StartOfDayUnix(parsedDate.ToDateTime(TimeOnly.MinValue));
        if (Kind == PartnerKind.Customer && parsedDate > DateOnly.FromDateTime(BeijingTime.Today))
        {
            return "客户交易日期不能晚于今天。";
        }

        if (string.IsNullOrWhiteSpace(SelectedTransactionType))
        {
            return "请选择交易类型。";
        }

        if (!MoneyPrecision.TryParseStrictDecimal(AmountText, out amount)
            || amount <= 0m
            || amount > FinanceDomainHelper.MaxFinanceDocumentAmount
            || !FinanceDomainHelper.HasAtMostDecimals(amount, 4))
        {
            return $"交易金额必须是大于 0、最多 4 位小数的合法数字（禁止千分位逗号，上限 {FinanceDomainHelper.MaxFinanceDocumentAmount:N2}）。";
        }
        amount = Math.Round(amount, 4, MidpointRounding.AwayFromZero);
        if (amount <= 0m)
        {
            return "交易金额四舍五入后必须大于 0。";
        }

        var remarkTrim = (Remark ?? string.Empty).Trim();
        if (Kind == PartnerKind.Customer && string.IsNullOrWhiteSpace(remarkTrim))
        {
            return "客户手工记账必须填写备注说明。";
        }
        if (ShowDirectionSelector && string.IsNullOrWhiteSpace(remarkTrim))
        {
            return "手工调账必须填写备注原因。";
        }
        if (remarkTrim.Length > 500)
        {
            return "备注不能超过 500 个字符。";
        }
        if ((SourceCode ?? string.Empty).Trim().Length > 64)
        {
            return "关联单据号不能超过 64 个字符。";
        }
        return null;
    }

    [RelayCommand]
    public async Task SubmitTransactionAsync()
    {
        if (IsSubmitting) return;
        FormError = string.Empty;

        var err = ValidateForm(out var unixTime, out var amount);
        if (!string.IsNullOrEmpty(err))
        {
            FormError = err;
            return;
        }

        IsSubmitting = true;
        try
        {
            var annexList = FormAttachments.Count > 0
                ? FormAttachments.Select(x => x.Reference).ToList()
                : null;
            var remarkTrim = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim();
            var sourceCodeTrim = string.IsNullOrWhiteSpace(SourceCode) ? null : SourceCode.Trim();

            var result = await _submitCoordinator.ExecuteAsync<bool>(async (idempotencyKey, ct) =>
            {
                if (Kind == PartnerKind.Customer)
                {
                    var req = new CustomerTransactionAddRequest
                    {
                        CustomerId = PartnerId,
                        Time = unixTime,
                        TransactionType = SelectedTransactionType,
                        Direction = CustomerTransactionTypes.DirectionDecrease,
                        IdempotencyKey = idempotencyKey,
                        Amount = amount,
                        Annex = annexList,
                        Remark = remarkTrim
                    };
                    await _apiClient.AddCustomerTransactionAsync(req, ct);
                }
                else if (Kind == PartnerKind.Supplier)
                {
                    var req = new SupplierTransactionAddRequest
                    {
                        SupplierId = PartnerId,
                        Time = unixTime,
                        TransactionType = SelectedTransactionType,
                        Direction = ShowDirectionSelector ? SelectedDirection : null,
                        IdempotencyKey = idempotencyKey,
                        Amount = amount,
                        SourceCode = sourceCodeTrim,
                        Annex = annexList,
                        Remark = remarkTrim
                    };
                    await _apiClient.AddSupplierTransactionAsync(req, ct);
                }
                else
                {
                    var req = new CarrierTransactionAddRequest
                    {
                        CarrierId = PartnerId,
                        Time = unixTime,
                        TransactionType = SelectedTransactionType,
                        Direction = ShowDirectionSelector ? SelectedDirection : null,
                        IdempotencyKey = idempotencyKey,
                        Amount = amount,
                        SourceCode = sourceCodeTrim,
                        Annex = annexList,
                        Remark = remarkTrim
                    };
                    await _apiClient.AddCarrierTransactionAsync(req, ct);
                }
                return true;
            });

            if (result.Outcome == IdempotentSubmitOutcome.Succeeded)
            {
                HasDataChanged = true;
                IsUncertainLocked = false;
                if (Kind == PartnerKind.Customer)
                {
                    // 客户接口不直接回传新余额，按回款/退货冲减本地乐观刷新，并在父页关闭后重新拉取真源
                    var net = PrimaryBalance - SecondaryBalance - amount;
                    if (net >= 0m)
                    {
                        PrimaryBalance = Math.Round(net, 4, MidpointRounding.AwayFromZero);
                        SecondaryBalance = 0m;
                    }
                    else
                    {
                        PrimaryBalance = 0m;
                        SecondaryBalance = Math.Round(-net, 4, MidpointRounding.AwayFromZero);
                    }
                }
                IsAddPanelOpen = false;
                ResetFormState();
                Page = 1;
                await LoadPageAsync();
            }
            else if (result.Outcome == IdempotentSubmitOutcome.UncertainLocked)
            {
                IsUncertainLocked = true;
                FormError = result.ErrorMessage ?? "网络或服务异常导致提交结果未确认，请点击「重试确认」沿用原防重凭证。";
            }
            else
            {
                IsUncertainLocked = false;
                FormError = result.ErrorMessage ?? "记账提交失败。";
            }
        }
        finally
        {
            IsSubmitting = false;
        }
    }
}
