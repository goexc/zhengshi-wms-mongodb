using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Finance;

public sealed class CandidatePaymentRowVm
{
    public CustomerAcceptancePaymentItem Raw { get; }
    public string Id => Raw.Id;
    public string Code => string.IsNullOrWhiteSpace(Raw.Code) ? Raw.Id : Raw.Code;
    public string DateText => BeijingTime.FormatDate(Raw.Time);
    public string AmountText => FinanceDomainHelper.FormatMoney2(Raw.Amount);
    public string Remark => Raw.Remark;
    public int AnnexCount => Raw.Annex.Count;

    public CandidatePaymentRowVm(CustomerAcceptancePaymentItem raw) => Raw = raw;
}

/// <summary>
/// 确认客户承兑到账弹窗 ViewModel：
/// 支持「生成新的回款并冲减应收」与「关联既有等额人工回款（不重复扣应收）」双模式，
/// 全程使用 IdempotentWriteCoordinator 与乐观锁 version 防重。
/// </summary>
public sealed partial class AcceptanceRedeemViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly IdempotentWriteCoordinator _coordinator = new("acceptance-redeem");

    public CustomerAcceptanceItem Target { get; }
    public string HeaderSummary => $"{Target.CustomerName} · 票号 {Target.BillNumber} · 票面 {FinanceDomainHelper.FormatMoney2(Target.Amount)}";
    public string ReceivedDateHint => Target.ReceivedDate > 0 ? $"收票日期：{BeijingTime.FormatDate(Target.ReceivedDate)}（到账日期不得早于此日）" : string.Empty;

    public ObservableCollection<CandidatePaymentRowVm> CandidatePayments { get; } = [];
    public ObservableCollection<AttachmentItemModel> RedemptionAttachments { get; } = [];

    [ObservableProperty] private bool _isCreatePaymentMode = true;
    [ObservableProperty] private bool _isLinkExistingMode;
    [ObservableProperty] private string _redemptionDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private CandidatePaymentRowVm? _selectedCandidatePayment;
    [ObservableProperty] private bool _isLoadingPayments;
    [ObservableProperty] private int _paymentPage = 1;
    [ObservableProperty] private int _paymentPageSize = 20;
    [ObservableProperty] private long _paymentTotalCount;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isUncertainLocked;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _paymentsHint = string.Empty;

    public bool CanEditFields => !IsBusy && !IsUncertainLocked;
    public int PaymentTotalPages => Math.Max(1, (int)Math.Ceiling(PaymentTotalCount / (double)Math.Max(1, PaymentPageSize)));
    public bool CanPrevPaymentPage => !IsLoadingPayments && CanEditFields && PaymentPage > 1;
    public bool CanNextPaymentPage => !IsLoadingPayments && CanEditFields && PaymentPage < PaymentTotalPages;
    public string PaymentPageSummaryText => $"第 {PaymentPage} / {PaymentTotalPages} 页（共 {PaymentTotalCount} 条）";
    public string SubmitButtonText => IsUncertainLocked ? "重试确认（沿用原防重凭证）" : "确认到账";

    public event Action? Redeemed;

    public AcceptanceRedeemViewModel(IWmsApiClient apiClient, IDialogService dialogs, CustomerAcceptanceItem target)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Target = target;
    }

    partial void OnIsCreatePaymentModeChanged(bool value)
    {
        if (value) IsLinkExistingMode = false;
    }

    partial void OnIsLinkExistingModeChanged(bool value)
    {
        if (value)
        {
            IsCreatePaymentMode = false;
            PaymentPage = 1;
            _ = LoadCandidatePaymentsAsync();
        }
    }

    partial void OnIsLoadingPaymentsChanged(bool value) => NotifyPaymentPager();
    partial void OnPaymentPageChanged(int value) => NotifyPaymentPager();
    partial void OnPaymentTotalCountChanged(long value) => NotifyPaymentPager();

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditFields));
        NotifyPaymentPager();
    }

    partial void OnIsUncertainLockedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditFields));
        OnPropertyChanged(nameof(SubmitButtonText));
        NotifyPaymentPager();
    }

    private void NotifyPaymentPager()
    {
        OnPropertyChanged(nameof(PaymentTotalPages));
        OnPropertyChanged(nameof(CanPrevPaymentPage));
        OnPropertyChanged(nameof(CanNextPaymentPage));
        OnPropertyChanged(nameof(PaymentPageSummaryText));
    }

    [RelayCommand]
    private async Task PrevPaymentPageAsync()
    {
        if (!CanPrevPaymentPage) return;
        PaymentPage--;
        await LoadCandidatePaymentsAsync();
    }

    [RelayCommand]
    private async Task NextPaymentPageAsync()
    {
        if (!CanNextPaymentPage) return;
        PaymentPage++;
        await LoadCandidatePaymentsAsync();
    }

    [RelayCommand]
    public async Task LoadCandidatePaymentsAsync()
    {
        if (IsLoadingPayments) return;
        IsLoadingPayments = true;
        PaymentsHint = string.Empty;
        try
        {
            var data = await _apiClient.GetCustomerAcceptancePaymentsAsync(Target.CustomerId, Target.Amount, page: PaymentPage, size: PaymentPageSize);
            PaymentTotalCount = data.Total;
            CandidatePayments.Clear();
            foreach (var p in data.List)
            {
                CandidatePayments.Add(new CandidatePaymentRowVm(p));
            }
            SelectedCandidatePayment = null;
            PaymentsHint = PaymentTotalCount == 0
                ? $"未找到同客户、等额（{FinanceDomainHelper.FormatMoney2(Target.Amount)}）且未被占用的既有人工回款，可改用「生成新的回款」模式。"
                : $"共匹配到 {PaymentTotalCount} 条可关联的既有人工回款，请手动勾选对应记录（关联后不会重复扣减应收余额）。";
        }
        catch (Exception ex)
        {
            PaymentsHint = $"查询可关联回款失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoadingPayments = false;
        }
    }

    [RelayCommand]
    private async Task UploadAttachmentsAsync()
    {
        if (!CanEditFields) return;
        var files = _dialogs.PickAttachmentFiles("选择到账凭证（图片/PDF/OFD/Word/Excel，最多 10 个）");
        if (files is null || files.Count == 0) return;
        await UploadFilesAsync(files);
    }

    public async Task UploadFilesAsync(IReadOnlyList<string> filePaths)
    {
        if (!CanEditFields) return;
        var remaining = FinanceDomainHelper.MaxAttachmentsPerGroup - RedemptionAttachments.Count;
        if (remaining <= 0)
        {
            ErrorMessage = $"最多上传 {FinanceDomainHelper.MaxAttachmentsPerGroup} 个到账凭证附件。";
            return;
        }

        IsBusy = true;
        ErrorMessage = string.Empty;
        try
        {
            foreach (var file in filePaths.Take(remaining))
            {
                var url = await _apiClient.UploadScopedImageAsync(file, ClientConstants.AcceptanceRedemptionImageScope);
                if (!RedemptionAttachments.Any(x => string.Equals(x.Reference, url, StringComparison.Ordinal)))
                {
                    RedemptionAttachments.Add(AttachmentItemModel.FromReference(url));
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
        RedemptionAttachments.Remove(item);
    }

    [RelayCommand]
    private async Task PreviewAttachmentAsync(AttachmentItemModel? item)
    {
        if (item is null) return;
        await _dialogs.OpenAttachmentAsync(item.Reference, RedemptionAttachments.Select(x => x.Reference).ToList());
    }

    public string? Validate()
    {
        var dateErr = FinanceDomainHelper.ValidateRedemptionDate(RedemptionDateText, Target.ReceivedDate);
        if (!string.IsNullOrEmpty(dateErr)) return dateErr;

        if (IsLinkExistingMode)
        {
            if (IsLoadingPayments)
            {
                return "正在加载可关联人工回款，请稍候。";
            }
            if (SelectedCandidatePayment is null)
            {
                return "请在下方列表中手动选择一条要关联的既有人工回款记录。";
            }
            if (MoneyPrecision.ToCents(SelectedCandidatePayment.Raw.Amount) != MoneyPrecision.ToCents(Target.Amount))
            {
                return "所选人工回款金额与承兑票面金额不一致，无法关联。";
            }
        }
        if ((Remark ?? string.Empty).Trim().Length > 1000)
        {
            return "备注不能超过 1000 个字符。";
        }
        return null;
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
            var reqAnnex = RedemptionAttachments.Select(x => x.Reference).ToList();
            var remarkTrim = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim();
            var linkedTxId = IsLinkExistingMode ? SelectedCandidatePayment?.Id : null;

            var result = await _coordinator.ExecuteAsync<CustomerAcceptanceItem>((idempotencyKey, ct) =>
            {
                var req = new CustomerAcceptanceRedeemRequest
                {
                    Id = Target.Id,
                    Version = Target.Version,
                    RedemptionDate = RedemptionDateText.Trim(),
                    RedemptionAnnex = reqAnnex.Count > 0 ? reqAnnex : null,
                    Remark = remarkTrim,
                    IdempotencyKey = idempotencyKey,
                    TransactionId = linkedTxId
                };
                return _apiClient.RedeemCustomerAcceptanceAsync(req, ct);
            });

            if (result.Outcome == IdempotentSubmitOutcome.Succeeded)
            {
                IsUncertainLocked = false;
                Redeemed?.Invoke();
            }
            else if (result.Outcome == IdempotentSubmitOutcome.UncertainLocked)
            {
                IsUncertainLocked = true;
                ErrorMessage = result.ErrorMessage ?? "到账确认结果未明，已锁定表单防止重复扣减应收，请点击「重试确认」。";
            }
            else
            {
                IsUncertainLocked = false;
                ErrorMessage = result.ErrorMessage ?? "确认到账失败。";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}
