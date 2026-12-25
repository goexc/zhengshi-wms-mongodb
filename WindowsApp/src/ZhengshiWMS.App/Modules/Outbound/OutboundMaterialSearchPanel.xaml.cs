using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Outbound;

public partial class OutboundMaterialSearchPanel : UserControl
{
    public OutboundMaterialSearchPanel()
    {
        InitializeComponent();
    }

    private void OnSearchBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not OutboundMaterialSearchViewModel vm) return;

        if (e.Key == Key.Enter && vm.SearchCommand.CanExecute(null))
        {
            e.Handled = true;
            vm.SearchCommand.Execute(null);
        }
        else if (e.Key == Key.Escape && vm.HasFilter && vm.ResetFiltersCommand.CanExecute(null))
        {
            e.Handled = true;
            vm.ResetFiltersCommand.Execute(null);
        }
    }
}
