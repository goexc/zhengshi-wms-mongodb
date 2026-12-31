using Avalonia.Controls;
using Avalonia.Input;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public partial class InboundListView : UserControl
{
    public InboundListView()
    {
        InitializeComponent();
    }

    private void Filter_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is InboundListViewModel vm)
        {
            e.Handled = true;
            if (vm.QueryCommand.CanExecute(null))
            {
                _ = vm.QueryCommand.ExecuteAsync(null);
            }
        }
    }
}
