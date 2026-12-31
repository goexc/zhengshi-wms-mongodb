using System.Text;
using SkiaSharp;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Linux.Infrastructure.Printing;

namespace ZhengshiWMS.Linux.Tests;

public sealed class SkiaDeliveryPrintEngineTests
{
    [Theory]
    [InlineData(DeliveryPaperPresets.A5LandscapeA5R, 1240, 874)]
    [InlineData(DeliveryPaperPresets.A5Portrait, 874, 1240)]
    [InlineData(DeliveryPaperPresets.A4TwoUp, 1240, 1754)]
    public void RenderPreviewPng_ProducesExpectedDimensionsAndNonBlankContent(string presetKey, int expectedWidth, int expectedHeight)
    {
        var doc = SkiaDeliveryPrintEngine.CreateSampleDocument();
        var plan = DeliveryPrintPlanner.BuildPlan(doc.Materials, presetKey, copies: 2);
        var png = SkiaDeliveryPrintEngine.RenderPreviewPng(doc, plan, pageIndex: 0, dpi: 150);

        Assert.NotEmpty(png);
        using var bmp = SKBitmap.Decode(png);
        Assert.NotNull(bmp);
        Assert.InRange(bmp!.Width, expectedWidth - 2, expectedWidth + 2);
        Assert.InRange(bmp.Height, expectedHeight - 2, expectedHeight + 2);

        // 确认画布上存在非白色墨迹像素（文字、表格线与二维码）
        var darkPixels = 0;
        for (var y = 0; y < bmp.Height; y += 4)
        {
            for (var x = 0; x < bmp.Width; x += 4)
            {
                var px = bmp.GetPixel(x, y);
                if (px.Red < 100 && px.Green < 100 && px.Blue < 100)
                {
                    darkPixels++;
                }
            }
        }
        Assert.True(darkPixels > 200, $"预期存在足够多的墨迹像素，实际={darkPixels}");
    }

    [Fact]
    public void RenderPdfBytes_A5R_And_Rotated90_ProducesValidPdfHeader()
    {
        var doc = SkiaDeliveryPrintEngine.CreateSampleDocument();
        var plan = DeliveryPrintPlanner.BuildPlan(doc.Materials, DeliveryPaperPresets.A5LandscapeA5R, copies: 2);

        var pdfNormal = SkiaDeliveryPrintEngine.RenderPdfBytes(doc, plan, rotateLandscape90Cw: false);
        Assert.True(pdfNormal.Length > 2000);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdfNormal, 0, 8));

        var pdfRotated = SkiaDeliveryPrintEngine.RenderPdfBytes(doc, plan, rotateLandscape90Cw: true);
        Assert.True(pdfRotated.Length > 2000);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdfRotated, 0, 8));
    }

    [Fact]
    public void QrCodeHelper_GeneratesValidPngBitmap()
    {
        var png = LinuxQrCodeHelper.EncodeOrderQrPng("CK20261231001", pixelsPerModule: 8);
        Assert.NotEmpty(png);
        using var bmp = SKBitmap.Decode(png);
        Assert.NotNull(bmp);
        Assert.Equal(bmp!.Width, bmp.Height);
        Assert.True(bmp.Width >= 100);
    }
}
