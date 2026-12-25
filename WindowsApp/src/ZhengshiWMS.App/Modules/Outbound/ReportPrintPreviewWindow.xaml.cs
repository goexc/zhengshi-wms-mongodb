using System.Windows;
using System.Windows.Interop;
using Wpf.Ui.Controls;

namespace ZhengshiWMS.App.Modules.Outbound;

public partial class ReportPrintPreviewWindow : FluentWindow
{
    private readonly ReportPrintPreviewViewModel _vm;

    public ReportPrintPreviewWindow(ReportPrintPreviewViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
    }

    private void OnOpenPrinterPropertiesClick(object sender, RoutedEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        _vm.OpenPrinterProperties(hwnd);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
