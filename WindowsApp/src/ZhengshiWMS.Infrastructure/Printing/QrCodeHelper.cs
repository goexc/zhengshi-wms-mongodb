using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace ZhengshiWMS.Infrastructure.Printing;

public sealed record BgraBitmapData(int Width, int Height, byte[] Pixels);

public static class QrCodeHelper
{
    public static byte[] EncodeOrderQrPng(string code, int pixelsPerModule = 12)
    {
        var trimmed = code?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return [];
        }

        using var generator = new QRCodeGenerator();
        using var qrData = generator.CreateQrCode(trimmed, QRCodeGenerator.ECCLevel.H);
        using var pngQr = new PngByteQRCode(qrData);
        return pngQr.GetGraphic(pixelsPerModule);
    }

    public static BitmapSource? DecodeBitmapSource(byte[] imageBytes)
    {
        if (imageBytes is null || imageBytes.Length == 0)
        {
            return null;
        }
        using var ms = new MemoryStream(imageBytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = ms;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static BgraBitmapData? DecodeToBgra(byte[] imageBytes)
    {
        var src = DecodeBitmapSource(imageBytes);
        if (src is null)
        {
            return null;
        }
        var converted = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        var w = converted.PixelWidth;
        var h = converted.PixelHeight;
        var pixels = new byte[w * h * 4];
        converted.CopyPixels(pixels, w * 4, 0);
        return new BgraBitmapData(w, h, pixels);
    }

    public static BitmapSource CreateFrozenBitmapSource(BgraBitmapData bgra, double dpi = 96.0)
    {
        var bmp = BitmapSource.Create(
            bgra.Width,
            bgra.Height,
            dpi,
            dpi,
            PixelFormats.Bgra32,
            null,
            bgra.Pixels,
            bgra.Width * 4);
        bmp.Freeze();
        return bmp;
    }
}
