using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

public partial class OutboundCorrectWindow : Window
{
    public OutboundCorrectWindow()
    {
        InitializeComponent();
    }

    public OutboundCorrectWindow(OutboundCorrectViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.RequestClose += ok => Close(ok);
        Opened += async (_, _) => await viewModel.InitializeAsync();
    }
}
