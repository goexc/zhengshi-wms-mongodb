using Avalonia.Controls;
using Avalonia.Input;

namespace ZhengshiWMS.Linux.App.Modules.Partners;

public partial class PartnerListView : UserControl
{
    public PartnerListView() => InitializeComponent();

    private void Filter_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is PartnerListViewModelBase vm && vm.QueryCommand.CanExecute(null))
        {
            e.Handled = true;
            _ = vm.QueryCommand.ExecuteAsync(null);
        }
    }
}
