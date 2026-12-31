using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ZhengshiWMS.Linux.App.Modules.Materials;

public partial class MaterialPricesWindow : Window
{
    public MaterialPricesWindow() => InitializeComponent();

    public MaterialPricesWindow(MaterialPricesViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        Opened += async (_, _) => await vm.LoadAsync();
    }

    private void CloseButton_OnClick(object? sender, RoutedEventArgs e) => Close();
}
