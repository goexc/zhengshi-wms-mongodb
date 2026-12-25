using System.ComponentModel;
using System.Globalization;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Finance;

public partial class InvoiceOpeningBalanceWindow : FluentWindow
{
    private readonly string _side;
    private readonly InvoiceReconciliationPartner _partner;
    private readonly Func<InvoiceOpeningSaveRequest, CancellationToken, Task> _submitAction;
    private readonly long _openingVersion;
    private bool _submitting;

    public InvoiceOpeningBalanceWindow(
        string side,
        InvoiceReconciliationPartner partner,
        Func<InvoiceOpeningSaveRequest, CancellationToken, Task> submitAction,
        InvoiceOpeningItem? existingOpening = null)
    {
        InitializeComponent();
        _side = side;
        _partner = partner;
        _submitAction = submitAction;
        _openingVersion = existingOpening is { Version: > 0 } ? existingOpening.Version : partner.OpeningVersion;

        var isSupplier = string.Equals(side, FinanceDocumentStatuses.SideSupplier, StringComparison.OrdinalIgnoreCase);
        PartnerHeaderText.Text = $"{(isSupplier ? "供应商" : "客户")}：{partner.PartnerName}";
        RuleHintText.Text = isSupplier
            ? "截点日期及之前的入库与进项发票不重复统计，并自动触发期间关账锁。正数表示「历史欠收供应商发票」，负数表示「供应商已提前预开发票」。"
            : "截点日期及之前的出库与销项发票不重复统计，并自动触发期间关账锁。正数表示「历史欠开客户发票」，负数表示「已提前预开客户发票」。";

        var asOfDate = existingOpening is { AsOfDate: > 0 } ? existingOpening.AsOfDate : partner.OpeningAsOfDate;
        var amount = existingOpening is not null ? existingOpening.Amount : partner.OpeningBalance;
        AsOfDateBox.Text = asOfDate > 0
            ? BeijingTime.FormatDate(asOfDate)
            : BeijingTime.FormatDate(BeijingTime.Today);
        AmountBox.Text = MoneyPrecision.RoundMoney(amount).ToString("0.00", CultureInfo.InvariantCulture);
        RemarkBox.Text = existingOpening?.Remark ?? string.Empty;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_submitting)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnTodayClick(object sender, RoutedEventArgs e)
        => AsOfDateBox.Text = BeijingTime.FormatDate(BeijingTime.Today);

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_submitting) return;
        DialogWindowHelper.SafeClose(this, false);
    }

    private async void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        if (_submitting) return;
        ErrorText.Visibility = Visibility.Collapsed;

        var dateRaw = (AsOfDateBox.Text ?? string.Empty).Trim();
        if (!BeijingTime.TryParseDate(dateRaw, out _))
        {
            ShowErr("请输入有效的期初截点日期（YYYY-MM-DD）。");
            return;
        }
        if (!MoneyPrecision.TryParseStrictDecimal(AmountBox.Text, out var amount, allowNegative: true)
            || Math.Abs(amount) > FinanceDomainHelper.MaxFinanceDocumentAmount
            || !FinanceDomainHelper.HasAtMostDecimals(amount, 2))
        {
            ShowErr($"期初差额必须是最多 2 位小数的合法数字（禁止千分位逗号，绝对值不超过 {FinanceDomainHelper.MaxFinanceDocumentAmount:N2}）。");
            return;
        }
        var remarkTrim = (RemarkBox.Text ?? string.Empty).Trim();
        if (remarkTrim.Length > 500)
        {
            ShowErr("备注不能超过 500 个字符。");
            return;
        }

        _submitting = true;
        ConfirmBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;
        try
        {
            var req = new InvoiceOpeningSaveRequest
            {
                PartnerType = _side,
                PartnerId = _partner.PartnerId,
                AsOfDate = dateRaw,
                Amount = MoneyPrecision.RoundMoney(amount),
                Remark = string.IsNullOrEmpty(remarkTrim) ? null : remarkTrim,
                Version = _openingVersion > 0 ? _openingVersion : null
            };
            await _submitAction(req, CancellationToken.None);
            _submitting = false;
            DialogWindowHelper.SafeClose(this, true);
        }
        catch (Exception ex)
        {
            ShowErr(ApiErrorFormatter.Format(ex));
        }
        finally
        {
            _submitting = false;
            ConfirmBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
        }
    }

    private void ShowErr(string msg)
    {
        ErrorText.Text = msg;
        ErrorText.Visibility = Visibility.Visible;
    }
}
