using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public partial class InboundRecordWindow : Window
{
    public InboundRecordWindow() => InitializeComponent();

    public InboundRecordWindow(InboundRecordViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        Opened += async (_, _) => await vm.LoadAsync();
    }

    private void CloseButton_OnClick(object? sender, RoutedEventArgs e) => Close();
}
