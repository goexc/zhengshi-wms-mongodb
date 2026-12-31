using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Materials;

public partial class MaterialQuoteEditWindow : Window
{
    public MaterialQuoteEditWindow() => InitializeComponent();

    public MaterialQuoteEditWindow(MaterialQuoteEditViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
    }
}
