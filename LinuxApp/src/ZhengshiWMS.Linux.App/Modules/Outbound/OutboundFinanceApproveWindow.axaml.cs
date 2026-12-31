using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

public partial class OutboundFinanceApproveWindow : Window
{
    public OutboundFinanceApproveWindow()
    {
        InitializeComponent();
    }

    public OutboundFinanceApproveWindow(OutboundFinanceApproveViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.RequestClose += ok => Close(ok);
        Opened += async (_, _) => await viewModel.InitializeAsync();
        Closed += (_, _) => viewModel.Dispose();
    }
}
