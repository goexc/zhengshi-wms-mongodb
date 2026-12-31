using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public partial class InvoiceEditWindow : Window
{
    public InvoiceEditWindow() => InitializeComponent();

    public InvoiceEditWindow(InvoiceEditViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.InitializeAsync();
    }
}
