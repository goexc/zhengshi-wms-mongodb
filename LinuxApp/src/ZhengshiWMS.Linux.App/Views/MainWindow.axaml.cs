using Avalonia.Controls;
using ZhengshiWMS.Linux.App.ViewModels;

namespace ZhengshiWMS.Linux.App.Views;

public partial class MainWindow : Window
{
    private readonly bool _allowMinimizeToTray;
    private bool _allowRealClose;

    public event Action? HiddenToTray;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainViewModel viewModel, bool allowMinimizeToTray) : this()
    {
        _allowMinimizeToTray = allowMinimizeToTray;
        DataContext = viewModel;

        Opened += async (_, _) => await viewModel.InitializeAsync();
        Closing += (_, args) =>
        {
            if (_allowRealClose || !_allowMinimizeToTray)
            {
                return;
            }
            args.Cancel = true;
            Hide();
            HiddenToTray?.Invoke();
        };
    }

    public void RestoreFromTray()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void CloseWithoutPrompt()
    {
        _allowRealClose = true;
        Close();
    }
}
