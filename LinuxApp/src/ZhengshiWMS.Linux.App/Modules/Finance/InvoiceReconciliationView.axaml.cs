using Avalonia.Controls;
using Avalonia.Input;

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public partial class InvoiceReconciliationView : UserControl
{
    public InvoiceReconciliationView() => InitializeComponent();

    private void Filter_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is InvoiceReconciliationViewModel vm && vm.QueryCommand.CanExecute(null))
        {
            e.Handled = true;
            _ = vm.QueryCommand.ExecuteAsync(null);
        }
    }
}
