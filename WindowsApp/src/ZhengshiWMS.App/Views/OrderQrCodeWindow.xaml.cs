using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Infrastructure.Printing;

namespace ZhengshiWMS.App.Views;

public partial class OrderQrCodeWindow : FluentWindow
{
    private readonly Action? _onPrintRequested;

    public OrderQrCodeWindow(OutboundOrderItem order, Action? onPrintRequested = null)
    {
        InitializeComponent();
        _onPrintRequested = onPrintRequested;

        var code = order.Code?.Trim() ?? string.Empty;
        Title = $"出库单号二维码 - {code}";
        TitleBarCtrl.Title = Title;
        CodeText.Text = code;
        MetaText.Text = $"客户：{order.CustomerName}    状态：{order.Status}";
        PrintBtn.Visibility = _onPrintRequested is not null ? Visibility.Visible : Visibility.Collapsed;

        var png = QrCodeHelper.EncodeOrderQrPng(code, pixelsPerModule: 12);
        QrImage.Source = QrCodeHelper.DecodeBitmapSource(png);
    }

    private void OnPrintClick(object sender, RoutedEventArgs e)
    {
        Close();
        _onPrintRequested?.Invoke();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
