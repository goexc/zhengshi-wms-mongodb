using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

public partial class OutboundRemoveWindow : Window
{
    public OutboundRemoveWindow()
    {
        InitializeComponent();
    }

    public OutboundRemoveWindow(OutboundRemoveViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.RequestClose += ok => Close(ok);
        Opened += async (_, _) => await viewModel.RefreshPreviewAsync();
    }
}
