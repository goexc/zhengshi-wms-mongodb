using Avalonia.Controls;
using ZhengshiWMS.Linux.App.ViewModels;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class ConfirmReceiptWindow : Window
{
    public ConfirmReceiptWindow()
    {
        InitializeComponent();
    }

    public ConfirmReceiptWindow(ConfirmReceiptViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.RequestClose += ok => Close(ok);
        Opened += async (_, _) => await viewModel.InitializeAsync();
    }
}
