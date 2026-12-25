using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Infrastructure.Printing;

namespace ZhengshiWMS.App.Views;

public partial class OrderQrCodeWindow : FluentWindow
{
    private readonly Action? _onPrintRequested;

    public OrderQrCodeWindow(OutboundOrderItem order, Action? onPrintRequested = null)
        : this("出库单号二维码", order.Code?.Trim() ?? string.Empty, $"客户：{order.CustomerName}    状态：{order.Status}", onPrintRequested)
    {
    }

    public OrderQrCodeWindow(string titlePrefix, string code, string metaText, Action? onPrintRequested = null)
    {
        InitializeComponent();
        _onPrintRequested = onPrintRequested;

        var cleanCode = code?.Trim() ?? string.Empty;
        Title = $"{titlePrefix} - {cleanCode}";
        TitleBarCtrl.Title = Title;
        CodeText.Text = cleanCode;
        MetaText.Text = metaText;
        PrintBtn.Visibility = _onPrintRequested is not null ? Visibility.Visible : Visibility.Collapsed;

        var png = QrCodeHelper.EncodeOrderQrPng(cleanCode, pixelsPerModule: 12);
        QrImage.Source = QrCodeHelper.DecodeBitmapSource(png);
    }

    private void OnPrintClick(object sender, RoutedEventArgs e)
    {
        Close();
        _onPrintRequested?.Invoke();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
