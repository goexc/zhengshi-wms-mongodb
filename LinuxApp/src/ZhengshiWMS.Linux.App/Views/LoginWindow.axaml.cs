using Avalonia.Controls;
using Avalonia.Input;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.ViewModels;

namespace ZhengshiWMS.Linux.App.Views;

public partial class LoginWindow : Window
{
    public UserSession? AuthenticatedSession { get; private set; }

    public LoginWindow()
    {
        InitializeComponent();
    }

    public LoginWindow(LoginViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.LoginSucceeded += session =>
        {
            AuthenticatedSession = session;
            Close(true);
        };
        viewModel.FocusPasswordRequested += () =>
        {
            PasswordBox.Focus();
            PasswordBox.SelectAll();
        };

        Opened += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(viewModel.Mobile))
            {
                MobileBox.Focus();
            }
            else
            {
                PasswordBox.Focus();
            }
        };
    }

    private void Input_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is LoginViewModel vm && vm.LoginCommand.CanExecute(null))
        {
            vm.LoginCommand.Execute(null);
            e.Handled = true;
        }
    }
}
