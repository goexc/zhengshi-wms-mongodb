using Avalonia.Controls;
using ZhengshiWMS.Linux.App.ViewModels;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class ChangePasswordWindow : Window
{
    public ChangePasswordWindow()
    {
        InitializeComponent();
    }

    public ChangePasswordWindow(ChangePasswordViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.RequestClose += ok => Close(ok);
    }
}
