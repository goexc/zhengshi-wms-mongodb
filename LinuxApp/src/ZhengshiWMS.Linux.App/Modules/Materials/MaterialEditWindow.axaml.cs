using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Materials;

public partial class MaterialEditWindow : Window
{
    public MaterialEditWindow() => InitializeComponent();

    public MaterialEditWindow(MaterialEditViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
    }
}
