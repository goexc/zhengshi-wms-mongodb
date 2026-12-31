using Avalonia.Controls;
using Avalonia.Input;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

public partial class OutboundListView : UserControl
{
    public OutboundListView()
    {
        InitializeComponent();
    }

    private void ScanInputBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is OutboundListViewModel vm)
        {
            vm.ScanLookupCommand.Execute(null);
            if (sender is TextBox tb) tb.SelectAll();
            e.Handled = true;
        }
    }

    private void Filter_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is OutboundListViewModel vm)
        {
            vm.QueryCommand.Execute(null);
            e.Handled = true;
        }
    }
}
