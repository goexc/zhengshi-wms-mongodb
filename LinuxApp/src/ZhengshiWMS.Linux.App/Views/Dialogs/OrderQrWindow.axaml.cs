using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.Infrastructure.Printing;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class OrderQrWindow : Window
{
    private readonly string _code = string.Empty;
    private readonly IClipboardService? _clipboard;
    private readonly Func<Task>? _onPrintRequested;
    private Bitmap? _bitmap;

    public OrderQrWindow()
    {
        InitializeComponent();
    }

    public OrderQrWindow(OutboundOrderItem order, IClipboardService? clipboard, Func<Task>? onPrintRequested = null) : this()
    {
        _code = order.Code ?? string.Empty;
        _clipboard = clipboard;
        _onPrintRequested = onPrintRequested;

        Title = $"单号二维码 · {_code}";
        CodeText.Text = _code;
        MetaText.Text = $"{order.CustomerName} · {order.Type} · {BeijingTime.FormatDate(order.DepartureTime > 0 ? order.DepartureTime : order.CreatedAt)}";
        PrintBtn.IsVisible = onPrintRequested is not null;

        var png = LinuxQrCodeHelper.EncodeOrderQrPng(_code, pixelsPerModule: 12);
        if (png.Length > 0)
        {
            using var ms = new MemoryStream(png);
            _bitmap = new Bitmap(ms);
            QrImage.Source = _bitmap;
        }

        Closed += (_, _) => _bitmap?.Dispose();
    }

    private void CopyCode_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_code))
        {
            _clipboard?.SetText(_code);
        }
    }

    private void Print_OnClick(object? sender, RoutedEventArgs e)
    {
        Close();
        if (_onPrintRequested is not null)
        {
            _ = _onPrintRequested();
        }
    }

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();
}
