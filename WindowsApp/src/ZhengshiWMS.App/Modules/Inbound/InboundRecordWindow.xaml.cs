using System.Windows;
using Wpf.Ui.Controls;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundRecordWindow : FluentWindow
{
    private readonly InboundRecordViewModel _viewModel;

    public InboundRecordWindow(InboundRecordViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += async (_, _) => await _viewModel.LoadAsync();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
