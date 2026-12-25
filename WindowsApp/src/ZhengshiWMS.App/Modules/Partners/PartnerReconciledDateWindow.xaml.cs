using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Partners;

public partial class PartnerReconciledDateWindow : FluentWindow
{
    private readonly Func<string?, CancellationToken, Task> _submitAction;
    private bool _submitting;

    public PartnerReconciledDateWindow(
        string partnerKindLabel,
        string partnerName,
        long currentReconciledDateUnix,
        Func<string?, CancellationToken, Task> submitAction)
    {
        InitializeComponent();
        _submitAction = submitAction;
        PartnerHeaderText.Text = $"{partnerKindLabel}：{partnerName}";
        DateInputBox.Text = currentReconciledDateUnix > 0 ? BeijingTime.FormatDate(currentReconciledDateUnix) : string.Empty;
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
        => DateInputBox.Text = BeijingTime.FormatDate(BeijingTime.Today);

    private void OnClearClick(object sender, RoutedEventArgs e)
        => DateInputBox.Text = string.Empty;

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_submitting) return;
        DialogWindowHelper.SafeClose(this, false);
    }

    private async void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        if (_submitting) return;
        var raw = (DateInputBox.Text ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(raw) && !BeijingTime.TryParseDate(raw, out _))
        {
            ErrorText.Text = "日期格式不正确，请输入 YYYY-MM-DD（如 2026-12-31），或留空清除。";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        _submitting = true;
        ConfirmBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            await _submitAction(string.IsNullOrEmpty(raw) ? string.Empty : raw, CancellationToken.None);
            _submitting = false;
            DialogWindowHelper.SafeClose(this, true);
        }
        catch (Exception ex)
        {
            ErrorText.Text = ApiErrorFormatter.Format(ex);
            ErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            _submitting = false;
            ConfirmBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
        }
    }
}
