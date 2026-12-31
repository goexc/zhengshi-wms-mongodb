using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public partial class InboundRemoveWindow : Window
{
    public InboundRemoveWindow() => InitializeComponent();

    public InboundRemoveWindow(InboundRemoveViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.RefreshPreviewAsync();
    }
}
