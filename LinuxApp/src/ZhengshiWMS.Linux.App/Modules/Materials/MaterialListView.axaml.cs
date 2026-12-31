using Avalonia.Controls;
using Avalonia.Input;

namespace ZhengshiWMS.Linux.App.Modules.Materials;

public partial class MaterialListView : UserControl
{
    public MaterialListView() => InitializeComponent();

    private void Filter_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MaterialListViewModel vm && vm.QueryCommand.CanExecute(null))
        {
            e.Handled = true;
            _ = vm.QueryCommand.ExecuteAsync(null);
        }
    }
}
