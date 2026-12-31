using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public partial class InvoiceOpeningWindow : Window
{
    public InvoiceOpeningWindow() => InitializeComponent();

    public InvoiceOpeningWindow(InvoiceOpeningViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
    }
}
