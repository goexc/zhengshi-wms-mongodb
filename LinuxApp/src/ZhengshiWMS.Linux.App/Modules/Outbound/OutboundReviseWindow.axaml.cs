using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

public partial class OutboundReviseWindow : Window
{
    public OutboundReviseWindow()
    {
        InitializeComponent();
    }

    public OutboundReviseWindow(OutboundReviseViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.RequestClose += ok => Close(ok);
        Opened += async (_, _) => await viewModel.InitializeAsync();
    }
}
