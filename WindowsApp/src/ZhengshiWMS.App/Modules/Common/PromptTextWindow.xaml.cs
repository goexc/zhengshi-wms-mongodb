using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Converters;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Common;

/// <summary>
/// 通用单行/多行文本及密码输入弹窗（用于退回重签、作废原因、重置密码、定稿转定价等场景）。
/// </summary>
public partial class PromptTextWindow : FluentWindow
{
    private readonly bool _required;
    private readonly string _requiredMessage;
    private readonly bool _isPassword;
    private readonly bool _trimResult;

    public string ResultText { get; private set; } = string.Empty;

    public PromptTextWindow(
        string title,
        string prompt,
        string? placeholder = null,
        string confirmButtonText = "确 认",
        bool required = true,
        string requiredMessage = "内容不能为空",
        int maxLength = 200,
        string? initialValue = null,
        bool isPassword = false,
        bool trimResult = true)
    {
        InitializeComponent();
        Title = title;
        WindowTitleBar.Title = title;
        PromptLabel.Text = prompt;
        ConfirmBtn.Content = confirmButtonText;
        InputBox.MaxLength = maxLength;
        SecretBox.MaxLength = maxLength;
        _required = required;
        _requiredMessage = requiredMessage;
        _isPassword = isPassword;
        _trimResult = trimResult;

        if (!string.IsNullOrWhiteSpace(placeholder))
        {
            InputHint.SetPlaceholder(InputBox, placeholder);
            InputBox.ToolTip = placeholder;
            SecretBox.ToolTip = placeholder;
        }

        if (_isPassword)
        {
            InputBox.Visibility = Visibility.Collapsed;
            SecretBox.Visibility = Visibility.Visible;
            Height = 250;
            Loaded += (_, _) => SecretBox.Focus();
        }
        else
        {
            if (!string.IsNullOrEmpty(initialValue))
            {
                InputBox.Text = initialValue;
            }
            Loaded += (_, _) =>
            {
                InputBox.Focus();
                if (!string.IsNullOrEmpty(InputBox.Text))
                {
                    InputBox.SelectAll();
                }
            };
        }
    }

    private void OnSecretBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ConfirmAndClose();
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
        => DialogWindowHelper.SafeClose(this, false);

    private void OnConfirmClick(object sender, RoutedEventArgs e)
        => ConfirmAndClose();

    private void ConfirmAndClose()
    {
        var raw = _isPassword ? (SecretBox.Password ?? string.Empty) : (InputBox.Text ?? string.Empty);
        var text = _trimResult ? raw.Trim() : raw;
        if (_required && string.IsNullOrWhiteSpace(text))
        {
            ErrorText.Text = _requiredMessage;
            ErrorText.Visibility = Visibility.Visible;
            if (_isPassword) SecretBox.Focus(); else InputBox.Focus();
            return;
        }
        ResultText = text;
        DialogWindowHelper.SafeClose(this, true);
    }
}
