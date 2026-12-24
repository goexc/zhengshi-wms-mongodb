using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Views;

public partial class LoginWindow : FluentWindow
{
    private readonly LoginViewModel _vm;
    private bool _syncingPassword;

    public UserSession? AuthenticatedSession { get; private set; }

    public LoginWindow(LoginViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = _vm;

        _vm.LoginSucceeded += session =>
        {
            AuthenticatedSession = session;
            DialogResult = true;
            Close();
        };

        _vm.FocusPasswordRequested += () =>
        {
            _syncingPassword = true;
            PasswordInput.Password = string.Empty;
            _syncingPassword = false;
            if (_vm.ShowPassword) VisiblePasswordInput.Focus();
            else PasswordInput.Focus();
        };

        _vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(LoginViewModel.ShowPassword) && !_vm.ShowPassword)
            {
                _syncingPassword = true;
                PasswordInput.Password = _vm.Password;
                _syncingPassword = false;
            }
        };

        Loaded += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_vm.Mobile))
                MobileBox.Focus();
            else
                PasswordInput.Focus();
        };
    }

    private void OnPasswordBoxChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPassword) return;
        _vm.Password = PasswordInput.Password;
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm.LoginCommand.CanExecute(null))
        {
            _vm.LoginCommand.Execute(null);
        }
    }
}
