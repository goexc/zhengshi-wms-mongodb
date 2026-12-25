using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.App.Views;

public partial class ChangePasswordWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private bool _submitting;

    public ChangePasswordWindow(IWmsApiClient apiClient)
    {
        InitializeComponent();
        _apiClient = apiClient;
        Loaded += (_, _) => OldPasswordBox.Focus();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private async void OnSubmitClick(object sender, RoutedEventArgs e)
    {
        if (_submitting) return;
        ErrorBanner.Visibility = Visibility.Collapsed;

        var oldPwd = OldPasswordBox.Password;
        var newPwd = NewPasswordBox.Password;
        var confirmPwd = ConfirmPasswordBox.Password;

        if (string.IsNullOrWhiteSpace(oldPwd))
        {
            ShowError("请输入原密码。");
            OldPasswordBox.Focus();
            return;
        }
        if (string.IsNullOrWhiteSpace(newPwd) || newPwd.Length < 6)
        {
            ShowError("新密码长度不能少于 6 位。");
            NewPasswordBox.Focus();
            return;
        }
        if (string.Equals(oldPwd, newPwd, StringComparison.Ordinal))
        {
            ShowError("新密码不能与原密码相同。");
            NewPasswordBox.Focus();
            return;
        }
        if (!string.Equals(newPwd, confirmPwd, StringComparison.Ordinal))
        {
            ShowError("两次输入的新密码不一致，请核对。");
            ConfirmPasswordBox.Focus();
            return;
        }

        _submitting = true;
        SubmitBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;
        SubmitBtn.Content = "提交中…";

        try
        {
            await _apiClient.ChangePasswordAsync(oldPwd, newPwd);
            _submitting = false;
            DialogWindowHelper.SafeClose(this, true);
        }
        catch (Exception ex)
        {
            ShowError(ApiErrorFormatter.Format(ex));
        }
        finally
        {
            _submitting = false;
            SubmitBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
            SubmitBtn.Content = "确认修改";
        }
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
}
