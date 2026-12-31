using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public sealed partial class InvoiceOpeningViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly string _side;
    private readonly InvoiceReconciliationPartner _partner;

    [ObservableProperty] private string _asOfDateText;
    [ObservableProperty] private string _amountText;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"设置发票期初差额 · {_partner.PartnerName}";
    public string SideHint => string.Equals(_side, "supplier", StringComparison.OrdinalIgnoreCase)
        ? "正数表示期初尚缺供应商进项发票（应收票 > 已收票），负数表示期初多收进项票。"
        : "正数表示期初尚欠客户销项发票（应开票 > 已开票），负数表示期初多开销项票。";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public event Action<bool>? RequestClose;

    public InvoiceOpeningViewModel(IWmsApiClient apiClient, string side, InvoiceReconciliationPartner partner)
    {
        _apiClient = apiClient;
        _side = side;
        _partner = partner;
        _asOfDateText = partner.OpeningAsOfDate > 0
            ? BeijingTime.FormatDate(partner.OpeningAsOfDate)
            : BeijingTime.FormatDate(BeijingTime.Today);
        _amountText = partner.OpeningBalance.ToString("0.###", CultureInfo.InvariantCulture);
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        if (!BeijingTime.TryParseDate(AsOfDateText?.Trim() ?? string.Empty, out var asOfDate))
        {
            ErrorMessage = "期初截止日期格式不正确，请使用 YYYY-MM-DD。";
            return;
        }
        var amtText = (AmountText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(amtText)
            || !decimal.TryParse(amtText, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
        {
            ErrorMessage = "期初差额必须为有效数字（支持正/负/0）。";
            return;
        }

        IsSaving = true;
        try
        {
            await _apiClient.SaveInvoiceOpeningAsync(new InvoiceOpeningSaveRequest
            {
                PartnerType = _side,
                PartnerId = _partner.PartnerId,
                AsOfDate = asOfDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Amount = amount,
                Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                Version = _partner.OpeningVersion > 0 ? _partner.OpeningVersion : null
            });
            RequestClose?.Invoke(true);
        }
        catch (ApiBusinessException ex)
        {
            ErrorMessage = ex.Code == 409 ? "期初差额版本冲突（已被他人修改），请关闭刷新重进。" : ApiErrorFormatter.Format(ex);
        }
        catch (Exception ex) { ErrorMessage = $"保存期初差额失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() { if (!IsSaving) RequestClose?.Invoke(false); }
}
