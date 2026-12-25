using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.App.Modules.Partners;

public partial class PartnerStatusWindow : FluentWindow
{
    private readonly Func<string, CancellationToken, Task> _submitAction;
    private bool _submitting;

    public PartnerStatusWindow(
        string title,
        string targetName,
        string currentStatus,
        IReadOnlyList<string> availableStatuses,
        Func<string, CancellationToken, Task> submitAction)
    {
        InitializeComponent();
        _submitAction = submitAction;
        Title = title;
        TitleBarCtrl.Title = title;
        TargetInfoText.Text = $"目标单位：{targetName}（当前状态：{(string.IsNullOrWhiteSpace(currentStatus) ? "-" : currentStatus)}）";
        StatusCombo.ItemsSource = availableStatuses;
        StatusCombo.SelectedItem = availableStatuses.Contains(currentStatus)
            ? currentStatus
            : availableStatuses.FirstOrDefault();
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

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_submitting) return;
        DialogWindowHelper.SafeClose(this, false);
    }

    private async void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        if (_submitting) return;
        var selected = StatusCombo.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(selected))
        {
            ErrorText.Text = "请选择新状态。";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        _submitting = true;
        ConfirmBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            await _submitAction(selected, CancellationToken.None);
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
