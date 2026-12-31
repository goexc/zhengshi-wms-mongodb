using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class TextPromptWindow : Window
{
    private readonly bool _required;
    private readonly string _requiredMessage = "内容不能为空";

    public TextPromptWindow()
    {
        InitializeComponent();
    }

    public TextPromptWindow(
        string title,
        string prompt,
        string? placeholder = null,
        string confirmButtonText = "确 认",
        bool required = true,
        string requiredMessage = "内容不能为空",
        int maxLength = 300,
        string? initialValue = null) : this()
    {
        _required = required;
        _requiredMessage = requiredMessage;

        Title = title;
        TitleText.Text = title;
        PromptText.Text = prompt;
        InputBox.PlaceholderText = placeholder ?? string.Empty;
        InputBox.MaxLength = maxLength;
        InputBox.Text = initialValue ?? string.Empty;
        ConfirmBtn.Content = confirmButtonText;

        Opened += (_, _) => InputBox.Focus();
    }

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        var val = (InputBox.Text ?? string.Empty).Trim();
        if (_required && string.IsNullOrEmpty(val))
        {
            ErrorText.Text = _requiredMessage;
            ErrorText.IsVisible = true;
            InputBox.Focus();
            return;
        }
        Close(val);
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close(null);
}
