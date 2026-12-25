using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.App.Modules.Outbound;

/// <summary>
/// 出库单安全删除预览与提交状态机（严格复刻 web/src/views/outbound/receipt/components/useOutboundRemoval.ts）。
/// 保证预览 token 一次性使用、409 / 网络不确定时清空 token 且绝不自动重试。
/// </summary>
public sealed partial class OutboundRemoveViewModel : ObservableObject
{
    private readonly IOutboundApiClient _apiClient;
    private readonly string _orderId;
    private int _generation;

    public string OrderCode { get; }
    public ObservableCollection<OutboundRemoveInventory> InventoryRows { get; } = [];

    [ObservableProperty] private OutboundRemovePreview? _preview;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool HasPreview => Preview is not null;
    public bool IsBlocked => Preview is { Allowed: false };
    public bool ShowCreditHint => Preview is { CreditAfter: > 0m };
    public bool CanRefresh => !IsLoading && !IsSubmitting;
    public bool CanSubmit => !IsLoading && !IsSubmitting && Preview is { Allowed: true } && !string.IsNullOrWhiteSpace(Preview.PreviewToken);

    public string CustomerDisplay => string.IsNullOrWhiteSpace(Preview?.CustomerName) ? "—" : Preview!.CustomerName;
    public string StatusDisplay => Preview?.Status ?? "—";
    public string TransactionCountDisplay => Preview is null ? "—" : $"{Preview.TransactionCount} 条";
    public string ReceivableReductionDisplay => FormatMoney4(Preview?.ReceivableReduction);
    public string ReceivableBeforeDisplay => FormatMoney4(Preview?.ReceivableBefore);
    public string ReceivableAfterDisplay => FormatMoney4(Preview?.ReceivableAfter);
    public string CreditBeforeDisplay => FormatMoney4(Preview?.CreditBefore);
    public string CreditAfterDisplay => FormatMoney4(Preview?.CreditAfter);
    public string BlockReasonDisplay => string.IsNullOrWhiteSpace(Preview?.BlockReason) ? "当前出库单不可删除" : Preview!.BlockReason;

    public event Action? RemovedSucceeded;
    public event Action? OrderMissingDetected;

    public OutboundRemoveViewModel(IOutboundApiClient apiClient, string orderId, string orderCode)
    {
        _apiClient = apiClient;
        _orderId = orderId;
        OrderCode = orderCode;
    }

    partial void OnPreviewChanged(OutboundRemovePreview? value)
    {
        InventoryRows.Clear();
        if (value?.Inventorys is { Count: > 0 })
        {
            foreach (var inv in value.Inventorys)
            {
                InventoryRows.Add(inv);
            }
        }
        NotifyComputed();
    }

    partial void OnIsLoadingChanged(bool value) => NotifyComputed();
    partial void OnIsSubmittingChanged(bool value) => NotifyComputed();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(HasPreview));
        OnPropertyChanged(nameof(IsBlocked));
        OnPropertyChanged(nameof(ShowCreditHint));
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(CanSubmit));
        OnPropertyChanged(nameof(CustomerDisplay));
        OnPropertyChanged(nameof(StatusDisplay));
        OnPropertyChanged(nameof(TransactionCountDisplay));
        OnPropertyChanged(nameof(ReceivableReductionDisplay));
        OnPropertyChanged(nameof(ReceivableBeforeDisplay));
        OnPropertyChanged(nameof(ReceivableAfterDisplay));
        OnPropertyChanged(nameof(CreditBeforeDisplay));
        OnPropertyChanged(nameof(CreditAfterDisplay));
        OnPropertyChanged(nameof(BlockReasonDisplay));
    }

    [RelayCommand]
    public async Task RefreshPreviewAsync()
    {
        if (string.IsNullOrWhiteSpace(_orderId) || IsLoading || IsSubmitting) return;
        var ticket = ++_generation;
        Preview = null;
        ErrorMessage = string.Empty;
        IsLoading = true;

        try
        {
            var data = await _apiClient.GetOutboundRemovePreviewAsync(_orderId);
            if (ticket != _generation) return;

            if (!string.Equals(data.Id, _orderId, StringComparison.Ordinal)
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
            OrderMissingDetected?.Invoke();
        }
        catch (ApiBusinessException ex)
        {
            if (ticket == _generation)
            {
                ErrorMessage = string.IsNullOrWhiteSpace(ex.Message) ? "删除预览失败，请重新预览" : ex.Message;
            }
        }
        catch (Exception)
        {
            if (ticket == _generation)
            {
                ErrorMessage = "删除预览失败，请检查网络后重新预览。";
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
            await _apiClient.RemoveOutboundAsync(_orderId, token);
            if (ticket != _generation) return;
            Preview = null;
            RemovedSucceeded?.Invoke();
        }
        catch (ApiBusinessException ex)
        {
            if (ticket != _generation) return;
            // 任何失败均立即丢弃已用 preview_token，绝不复用
            Preview = null;
            ErrorMessage = ex.Code == 409
                ? "单据或关联数据已变化，原预览已失效，请重新预览后确认。"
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
