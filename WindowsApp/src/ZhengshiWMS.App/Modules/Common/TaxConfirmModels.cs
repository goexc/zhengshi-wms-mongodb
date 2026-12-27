using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;

namespace ZhengshiWMS.App.Modules.Common;

public sealed record TaxConfirmRequest(
    string PartnerKindLabel,
    string PartnerName,
    string PartnerDefaultTaxMode,
    string HeaderTaxMode,
    int IncludedLineCount,
    int ExcludedLineCount,
    decimal IncludedAmount,
    decimal ExcludedAmount,
    bool CanSavePartnerDefault,
    string? ExtraWarning = null,
    string ConfirmButtonText = "确认提交");

public sealed record TaxConfirmResult(bool Confirmed, string? SavePartnerDefaultMode = null)
{
    public static TaxConfirmResult Cancel { get; } = new(false, null);
    public static TaxConfirmResult Ok(string? saveMode = null) => new(true, saveMode);
}

public static class PartnerTaxHelper
{
    public static async Task TrySavePartnerDefaultTaxModeAsync(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        bool isCustomer,
        string partnerId,
        string partnerName,
        string? saveMode)
    {
        if (string.IsNullOrWhiteSpace(saveMode) || string.IsNullOrWhiteSpace(partnerId))
        {
            return;
        }
        var norm = TaxModes.NormalizePartnerDefault(saveMode);
        try
        {
            if (isCustomer)
            {
                await apiClient.SetCustomerDefaultTaxModeAsync(partnerId, norm);
            }
            else
            {
                await apiClient.SetSupplierDefaultTaxModeAsync(partnerId, norm);
            }
        }
        catch (Exception ex)
        {
            dialogs.ShowWarning(
                "默认计税方式未同步",
                $"单据已成功提交，但更新{(isCustomer ? "客户" : "供应商")}「{partnerName}」默认计税方式失败：{ApiErrorFormatter.Format(ex)}\r\n可稍后在往来单位档案中手动设置。");
        }
    }
}
