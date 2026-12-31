using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

/// <summary>
/// 入库单安全删除预览与提交状态机（严格保证 preview_token 一次性使用，遇 409 / 网络不确定时立即清空且绝不自动重试）。
/// </summary>
public sealed partial class InboundRemoveViewModel : ObservableObject
{
    private readonly IInboundApiClient _apiClient;
    private readonly string _receiptId;
    private int _generation;

    public string ReceiptCode { get; }

    [ObservableProperty] private InboundRemovePreview? _preview;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"安全删除入库单预览 · {ReceiptCode}";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasPreview => Preview is not null;
    public bool IsBlocked => Preview is { Allowed: false };
    public bool CanRefresh => !IsLoading && !IsSubmitting;
    public bool CanSubmit => !IsLoading && !IsSubmitting && Preview is { Allowed: true } && !string.IsNullOrWhiteSpace(Preview.PreviewToken);

    public bool IsSupplierSide => string.Equals(Preview?.PartnerType, "supplier", StringComparison.OrdinalIgnoreCase);
    public string PartnerLabel => IsSupplierSide ? "供应商" : "退货客户";
    public string PartnerNameDisplay => string.IsNullOrWhiteSpace(Preview?.PartnerName) ? "—" : Preview!.PartnerName;
    public string FinanceStatusDisplay => Preview is null ? "—" : InboundDomainHelper.FinanceStatusLabel(Preview.FinanceStatus);
    public string BalanceLabel => IsSupplierSide ? "供应商应付前 → 后" : "客户应收前 → 后";
    public string CreditLabel => IsSupplierSide ? "供应商预付前 → 后" : "客户贷项前 → 后";
    public string TransactionCountDisplay => Preview is null ? "—" : $"{Preview.TransactionCount} 条财务流水将被撤销";
    public string LedgerImpactDisplay => FormatMoney4(Preview?.LedgerImpact);
    public string BalanceBeforeDisplay => FormatMoney4(Preview?.BalanceBefore);
    public string BalanceAfterDisplay => FormatMoney4(Preview?.BalanceAfter);
    public string CreditBeforeDisplay => FormatMoney4(Preview?.CreditBefore);
    public string CreditAfterDisplay => FormatMoney4(Preview?.CreditAfter);
    public string BlockReasonDisplay => string.IsNullOrWhiteSpace(Preview?.BlockReason) ? "当前入库单不可删除" : Preview!.BlockReason;

    public event Action<bool>? RequestClose;

    public InboundRemoveViewModel(IInboundApiClient apiClient, string receiptId, string receiptCode)
    {
        _apiClient = apiClient;
        _receiptId = receiptId;
        ReceiptCode = receiptCode;
    }

    partial void OnPreviewChanged(InboundRemovePreview? value) => NotifyComputed();
    partial void OnIsLoadingChanged(bool value) => NotifyComputed();
    partial void OnIsSubmittingChanged(bool value) => NotifyComputed();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(HasPreview));
        OnPropertyChanged(nameof(IsBlocked));
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(CanSubmit));
        OnPropertyChanged(nameof(IsSupplierSide));
        OnPropertyChanged(nameof(PartnerLabel));
        OnPropertyChanged(nameof(PartnerNameDisplay));
        OnPropertyChanged(nameof(FinanceStatusDisplay));
        OnPropertyChanged(nameof(BalanceLabel));
        OnPropertyChanged(nameof(CreditLabel));
        OnPropertyChanged(nameof(TransactionCountDisplay));
        OnPropertyChanged(nameof(LedgerImpactDisplay));
        OnPropertyChanged(nameof(BalanceBeforeDisplay));
        OnPropertyChanged(nameof(BalanceAfterDisplay));
        OnPropertyChanged(nameof(CreditBeforeDisplay));
        OnPropertyChanged(nameof(CreditAfterDisplay));
        OnPropertyChanged(nameof(BlockReasonDisplay));
    }

    [RelayCommand]
    public async Task RefreshPreviewAsync()
    {
        if (string.IsNullOrWhiteSpace(_receiptId) || IsLoading || IsSubmitting) return;
        var ticket = ++_generation;
        Preview = null;
        ErrorMessage = string.Empty;
        IsLoading = true;

        try
        {
            var data = await _apiClient.GetInboundRemovePreviewAsync(_receiptId);
            if (ticket != _generation) return;

            if (!string.Equals(data.Id, _receiptId, StringComparison.Ordinal)
                || (data.Allowed && string.IsNullOrWhiteSpace(data.PreviewToken)))
            {
                ErrorMessage = "删除预览返回数据不完整，请点击「重新预览」。";
                return;
            }
            Preview = data;
        }
        catch (ApiBusinessException ex) when (ex.Code == 404)
        {
            if (ticket != _generation) return;
            Preview = null;
            ErrorMessage = "该入库单已不存在或已被删除，关闭窗口后请刷新列表。";
        }
        catch (Exception ex)
        {
            if (ticket == _generation) ErrorMessage = $"加载删除预览失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            if (ticket == _generation) IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task ConfirmRemoveAsync()
    {
        if (!CanSubmit || Preview is null) return;
        var ticket = _generation;
        var token = Preview.PreviewToken;

        IsSubmitting = true;
        ErrorMessage = string.Empty;
        try
        {
            await _apiClient.RemoveInboundReceiptAsync(_receiptId, token);
            if (ticket != _generation) return;
            Preview = null;
            RequestClose?.Invoke(true);
        }
        catch (ApiBusinessException ex)
        {
            if (ticket != _generation) return;
            Preview = null;
            ErrorMessage = ex.Code == 409
                ? "入库单或关联账务已发生变化，原预览令牌已失效，请重新预览后再确认。"
                : $"{ex.Message}，请重新预览后再确认。";
        }
        catch (Exception)
        {
            if (ticket != _generation) return;
            Preview = null;
            ErrorMessage = "删除结果未确认（网络异常或超时），系统不会自动重试，请点击「重新预览」或关闭后刷新列表核对。";
        }
        finally
        {
            if (ticket == _generation) IsSubmitting = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsSubmitting) RequestClose?.Invoke(false);
    }

    private static string FormatMoney4(decimal? value)
        => value.HasValue ? $"¥{value.Value.ToString("0.0000", CultureInfo.InvariantCulture)}" : "—";
}
