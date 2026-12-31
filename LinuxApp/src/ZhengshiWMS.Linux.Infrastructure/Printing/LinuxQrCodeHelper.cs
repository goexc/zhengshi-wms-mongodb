using QRCoder;
using SkiaSharp;

namespace ZhengshiWMS.Linux.Infrastructure.Printing;

/// <summary>
/// 跨平台二维码生成助手（基于 QRCoder PngByteQRCode，零 GDI+ 依赖，ECC-H 纠错等级与 WindowsApp 一致）。
/// </summary>
public static class LinuxQrCodeHelper
{
    public static byte[] EncodeOrderQrPng(string? content, int pixelsPerModule = 10)
    {
        var text = (content ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.H);
        var pngQr = new PngByteQRCode(data);
        return pngQr.GetGraphic(
            pixelsPerModule: Math.Clamp(pixelsPerModule, 4, 24),
            darkColorRgba: [17, 24, 39, 255],
            lightColorRgba: [255, 255, 255, 255],
            drawQuietZones: true);
    }

    public static SKBitmap? DecodeQrBitmap(string? content, int pixelsPerModule = 10)
    {
        var png = EncodeOrderQrPng(content, pixelsPerModule);
        if (png.Length == 0)
        {
            return null;
        }
        return SKBitmap.Decode(png);
    }
}
