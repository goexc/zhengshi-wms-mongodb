using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public enum MessageDialogKind
{
    Info,
    Warning,
    Error,
    Confirm
}

public partial class MessageDialogWindow : Window
{
    public MessageDialogWindow()
    {
        InitializeComponent();
    }

    public MessageDialogWindow(string title, string message, MessageDialogKind kind, bool isWarningStyle = false) : this()
    {
        Title = title;
        TitleText.Text = title;
        BodyText.Text = message;

        TitleText.Foreground = kind switch
        {
            MessageDialogKind.Error => new SolidColorBrush(Color.Parse("#B91C1C")),
            MessageDialogKind.Warning => new SolidColorBrush(Color.Parse("#B45309")),
            MessageDialogKind.Confirm when isWarningStyle => new SolidColorBrush(Color.Parse("#B45309")),
            _ => new SolidColorBrush(Color.Parse("#0F766E"))
        };

        if (kind == MessageDialogKind.Confirm)
        {
            CancelBtn.IsVisible = true;
            OkBtn.Content = isWarningStyle ? "确 认 执 行" : "确 定";
        }
        else
        {
            OkBtn.Content = "我知道了";
        }
    }

    private void OkBtn_OnClick(object? sender, RoutedEventArgs e) => Close(true);
    private void CancelBtn_OnClick(object? sender, RoutedEventArgs e) => Close(false);
}
