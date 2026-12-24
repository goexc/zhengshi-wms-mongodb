using System.Windows;
using System.Windows.Interop;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.ViewModels;

namespace ZhengshiWMS.App.Views;

public partial class DeliveryPrintPreviewWindow : FluentWindow
{
    private readonly DeliveryPrintPreviewViewModel _vm;

    public DeliveryPrintPreviewWindow(DeliveryPrintPreviewViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = _vm;
    }

    private void OnOpenPrinterPropertiesClick(object sender, RoutedEventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        _vm.OpenPrinterProperties(hwnd);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
