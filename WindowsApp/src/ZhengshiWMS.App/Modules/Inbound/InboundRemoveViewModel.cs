using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

/// <summary>
/// 入库单安全删除预览与提交状态机（严格遵守 preview_token 单次使用、失败/409/网络异常清空令牌且绝不自动重试）。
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

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasPreview => Preview is not null;
    public bool IsBlocked => Preview is { Allowed: false };
    public bool CanRefresh => !IsLoading && !IsSubmitting;
    public bool CanSubmit => !IsLoading && !IsSubmitting && Preview is { Allowed: true } && !string.IsNullOrWhiteSpace(Preview.PreviewToken);

    public bool IsSupplierSide => string.Equals(Preview?.PartnerType, "supplier", StringComparison.OrdinalIgnoreCase);
    public string PartnerRoleLabel => IsSupplierSide ? "供应商" : "退货客户";
    public string PartnerNameDisplay => string.IsNullOrWhiteSpace(Preview?.PartnerName) ? "—" : Preview!.PartnerName;
    public string TypeDisplay => string.IsNullOrWhiteSpace(Preview?.Type) ? "—" : Preview!.Type;
    public string StatusDisplay => string.IsNullOrWhiteSpace(Preview?.Status) ? "—" : Preview!.Status;
    public string FinanceStatusDisplay => Preview is null ? "—" : InboundDomainHelper.FinanceStatusLabel(Preview.FinanceStatus);
    public string BalanceLabel => IsSupplierSide ? "供应商应付余额" : "客户应收余额";
    public string CreditLabel => IsSupplierSide ? "供应商预付/抵扣" : "客户贷项余额";
    public string TransactionCountDisplay => Preview is null ? "—" : $"{Preview.TransactionCount} 条";
    public string LedgerImpactDisplay => FormatMoney4(Preview?.LedgerImpact);
    public string BalanceBeforeDisplay => FormatMoney4(Preview?.BalanceBefore);
    public string BalanceAfterDisplay => FormatMoney4(Preview?.BalanceAfter);
    public string CreditBeforeDisplay => FormatMoney4(Preview?.CreditBefore);
    public string CreditAfterDisplay => FormatMoney4(Preview?.CreditAfter);
    public string BlockReasonDisplay => string.IsNullOrWhiteSpace(Preview?.BlockReason) ? "当前入库单不可删除" : Preview!.BlockReason;

    public event Action? RemovedSucceeded;
    public event Action? ReceiptMissingDetected;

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
        OnPropertyChanged(nameof(PartnerRoleLabel));
        OnPropertyChanged(nameof(PartnerNameDisplay));
        OnPropertyChanged(nameof(TypeDisplay));
        OnPropertyChanged(nameof(StatusDisplay));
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
                ErrorMessage = "删除预览返回数据不完整，请点击「重新预览」后重试。";
                return;
            }
            Preview = data;
        }
        catch (ApiBusinessException ex) when (ex.Code == 404)
        {
            if (ticket != _generation) return;
            _generation++;
            Preview = null;
            ReceiptMissingDetected?.Invoke();
        }
        catch (ApiBusinessException ex)
        {
            if (ticket == _generation)
            {
                ErrorMessage = string.IsNullOrWhiteSpace(ex.Message) ? "获取删除预览失败，请重新预览" : ex.Message;
            }
        }
        catch (Exception)
        {
            if (ticket == _generation)
            {
                ErrorMessage = "获取删除预览失败，请检查网络后重新预览。";
            }
        }
        finally
        {
            if (ticket == _generation)
            {
                IsLoading = false;
            }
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
            RemovedSucceeded?.Invoke();
        }
        catch (ApiBusinessException ex)
        {
            if (ticket != _generation) return;
            Preview = null;
            ErrorMessage = ex.Code == 409
                ? "单据或关联流水已变化，原预览已失效，请重新预览后确认。"
                : $"{ex.Message}，请重新预览后确认。";
        }
        catch (Exception)
        {
            if (ticket != _generation) return;
            Preview = null;
            ErrorMessage = "删除结果未确认（网络异常或超时），请重新预览或刷新列表核对；系统不会自动重复提交。";
        }
        finally
        {
            if (ticket == _generation)
            {
                IsSubmitting = false;
            }
        }
    }

    private static string FormatMoney4(decimal? value)
        => value.HasValue ? $"¥{value.Value.ToString("0.0000", CultureInfo.InvariantCulture)}" : "—";
}
