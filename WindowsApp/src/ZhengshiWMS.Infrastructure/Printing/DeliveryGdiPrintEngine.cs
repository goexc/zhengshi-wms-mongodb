using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Infrastructure.Printing;

/// <summary>
/// 原生 Win32 GDI 送货单排版、1:1 所见即所得预览与直打引擎：
/// 完整复刻经小米 K200 (A5R 210×148mm) 与常规 A5/A4 打印机真机验证的矢量与位图绘制逻辑。
/// </summary>
public static class DeliveryGdiPrintEngine
{
    private const int PS_SOLID = 0;
    private const int PS_DASH = 1;
    private const int TRANSPARENT = 1;
    private const int FW_NORMAL = 400;
    private const int FW_BOLD = 700;
    private const int DEFAULT_CHARSET = 1;
    private const int OUT_DEFAULT_PRECIS = 0;
    private const int CLIP_DEFAULT_PRECIS = 0;
    private const int CLEARTYPE_QUALITY = 5;
    private const int DEFAULT_PITCH = 0;

    private const uint DT_LEFT = 0x00000000;
    private const uint DT_CENTER = 0x00000001;
    private const uint DT_RIGHT = 0x00000002;
    private const uint DT_VCENTER = 0x00000004;
    private const uint DT_SINGLELINE = 0x00000020;
    private const uint DT_CALCRECT = 0x00000400;
    private const uint DT_NOPREFIX = 0x00000800;
    private const uint DT_END_ELLIPSIS = 0x00008000;

    private const int HORZRES = 8;
    private const int VERTRES = 10;
    private const int LOGPIXELSX = 88;
    private const int LOGPIXELSY = 90;
    private const int BI_RGB = 0;
    private const uint DIB_RGB_COLORS = 0;
    private const uint SRCCOPY = 0x00CC0020;
    private const int HALFTONE = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOCINFOW
    {
        public int cbSize;
        public string lpszDocName;
        public string? lpszOutput;
        public string? lpszDatatype;
        public uint fwType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDCW(string lpszDriver, string lpszDevice, string? lpszOutput, IntPtr lpInitData);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int StartDocW(IntPtr hdc, ref DOCINFOW lpdi);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int EndDoc(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int AbortDoc(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int StartPage(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int EndPage(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hdc, int index);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreatePen(int iStyle, int cWidth, uint color);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(uint color);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFontW(
        int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight,
        uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet, uint iOutPrecision,
        uint iClipPrecision, uint iQuality, uint iPitchAndFamily, string pszFaceName);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern uint SetTextColor(IntPtr hdc, uint color);

    [DllImport("gdi32.dll")]
    private static extern bool MoveToEx(IntPtr hdc, int x, int y, IntPtr lppt);

    [DllImport("gdi32.dll")]
    private static extern bool LineTo(IntPtr hdc, int x, int y);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern int StretchDIBits(
        IntPtr hdc, int xDest, int yDest, int destWidth, int destHeight,
        int xSrc, int ySrc, int srcWidth, int srcHeight,
        IntPtr lpBits, ref BITMAPINFOHEADER lpbmi, uint iUsage, uint rop);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawTextW(IntPtr hdc, string lpchText, int cchText, ref RECT lprc, uint format);

    public static void PrintDirect(DeliveryPrintDocument document, string printerName, DeliveryPrintPlan plan, byte[]? devMode)
    {
        var trimmed = printerName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new InvalidOperationException("请先选择打印机");
        }

        IntPtr hdc;
        unsafe
        {
            fixed (byte* pDm = devMode)
            {
                var dmPtr = (devMode is not null && devMode.Length >= 220) ? (IntPtr)pDm : IntPtr.Zero;
                hdc = CreateDCW("WINSPOOL", trimmed, null, dmPtr);
            }
        }

        if (hdc == IntPtr.Zero)
        {
            throw new InvalidOperationException($"无法连接打印机「{trimmed}」，请确认打印机在线或驱动正常。");
        }

        try
        {
            var docTitle = string.IsNullOrWhiteSpace(document.Order.Code) ? "送货单" : $"送货单-{document.Order.Code.Trim()}";
            var docInfo = new DOCINFOW
            {
                cbSize = Marshal.SizeOf<DOCINFOW>(),
                lpszDocName = docTitle
            };
            if (StartDocW(hdc, ref docInfo) <= 0)
            {
                throw new InvalidOperationException($"无法在打印机「{trimmed}」创建打印任务。");
            }

            var completed = false;
            try
            {
                var dpiX = GetDeviceCaps(hdc, LOGPIXELSX);
                var dpiY = GetDeviceCaps(hdc, LOGPIXELSY);
                if (dpiX <= 0) dpiX = 300;
                if (dpiY <= 0) dpiY = 300;
                var pageWidth = GetDeviceCaps(hdc, HORZRES);
                var pageHeight = GetDeviceCaps(hdc, VERTRES);

                var qrBgra = BuildQrBgra(document.Order.Code);
                var rotateIfPortrait = plan.Spec.Key == DeliveryPaperPresets.A5LandscapeRotated;
                var wantLandscape = plan.Spec.PageWidthMm > plan.Spec.PageHeightMm;
                var needRotateFallback = rotateIfPortrait && wantLandscape && pageWidth < pageHeight;

                foreach (var physPage in plan.PhysicalPages)
                {
                    if (StartPage(hdc) <= 0)
                    {
                        throw new InvalidOperationException("打印页初始化失败");
                    }

                    if (needRotateFallback)
                    {
                        var rendered = RenderPageToBgra(document, plan, physPage, 300, drawPaperBorder: false, qrBgra);
                        var rotated = RotateBgra90Cw(rendered);
                        DrawBgraToDc(hdc, rotated, 0, 0, pageWidth, pageHeight);
                    }
                    else
                    {
                        RenderPhysicalPageToDc(hdc, pageWidth, pageHeight, dpiX, dpiY, document, plan, physPage, drawPaperBorder: false, qrBgra);
                    }

                    if (EndPage(hdc) <= 0)
                    {
                        throw new InvalidOperationException("打印页提交失败");
                    }
                }

                if (EndDoc(hdc) <= 0)
                {
                    throw new InvalidOperationException("打印任务提交失败");
                }
                completed = true;
            }
            finally
            {
                if (!completed)
                {
                    _ = AbortDoc(hdc);
                }
            }
        }
        finally
        {
            _ = DeleteDC(hdc);
        }
    }

    public static BgraBitmapData RenderPreviewBgra(DeliveryPrintDocument document, DeliveryPrintPlan plan, int pageIndex, int dpi = 150)
    {
        if (plan.PhysicalPages.Count == 0)
        {
            throw new InvalidOperationException("没有可预览的页面");
        }
        var clamped = Math.Clamp(pageIndex, 0, plan.PhysicalPages.Count - 1);
        var qrBgra = BuildQrBgra(document.Order.Code);
        return RenderPageToBgra(document, plan, plan.PhysicalPages[clamped], dpi, drawPaperBorder: true, qrBgra);
    }

    public static BitmapSource RenderPreviewBitmapSource(DeliveryPrintDocument document, DeliveryPrintPlan plan, int pageIndex, int dpi = 150)
    {
        var bgra = RenderPreviewBgra(document, plan, pageIndex, dpi);
        return QrCodeHelper.CreateFrozenBitmapSource(bgra, dpi);
    }

    public static BgraBitmapData RotateBgra90Cw(BgraBitmapData src)
    {
        var w = src.Width;
        var h = src.Height;
        var dstPixels = new byte[w * h * 4];
        var srcStride = w * 4;
        var dstStride = h * 4;

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var so = y * srcStride + x * 4;
                var nx = h - 1 - y;
                var ny = x;
                var doff = ny * dstStride + nx * 4;
                dstPixels[doff] = src.Pixels[so];
                dstPixels[doff + 1] = src.Pixels[so + 1];
                dstPixels[doff + 2] = src.Pixels[so + 2];
                dstPixels[doff + 3] = src.Pixels[so + 3];
            }
        }
        return new BgraBitmapData(h, w, dstPixels);
    }

    private static BgraBitmapData? BuildQrBgra(string code)
    {
        var png = QrCodeHelper.EncodeOrderQrPng(code, pixelsPerModule: 10);
        return png.Length > 0 ? QrCodeHelper.DecodeToBgra(png) : null;
    }

    private static BgraBitmapData RenderPageToBgra(
        DeliveryPrintDocument document,
        DeliveryPrintPlan plan,
        DeliveryPhysicalPage physPage,
        int dpi,
        bool drawPaperBorder,
        BgraBitmapData? qrBgra)
    {
        if (dpi <= 0) dpi = 150;
        var widthPx = (int)Math.Round(plan.Spec.PageWidthMm * dpi / 25.4);
        var heightPx = (int)Math.Round(plan.Spec.PageHeightMm * dpi / 25.4);
        if (widthPx <= 0 || heightPx <= 0)
        {
            throw new InvalidOperationException("无效页面尺寸");
        }

        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            throw new InvalidOperationException("无法获取屏幕绘制上下文");
        }

        try
        {
            var memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法创建离屏绘制上下文");
            }
            try
            {
                var bmi = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = widthPx,
                    biHeight = -heightPx,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB,
                    biSizeImage = (uint)(widthPx * heightPx * 4)
                };

                var hBitmap = CreateDIBSection(memDc, ref bmi, DIB_RGB_COLORS, out var bitsPtr, IntPtr.Zero, 0);
                if (hBitmap == IntPtr.Zero || bitsPtr == IntPtr.Zero)
                {
                    throw new InvalidOperationException("无法分配位图缓冲");
                }
                try
                {
                    var oldBmp = SelectObject(memDc, hBitmap);
                    try
                    {
                        var whiteBrush = CreateSolidBrush(Rgb(255, 255, 255));
                        if (whiteBrush != IntPtr.Zero)
                        {
                            var full = new RECT { Left = 0, Top = 0, Right = widthPx, Bottom = heightPx };
                            _ = FillRect(memDc, ref full, whiteBrush);
                            _ = DeleteObject(whiteBrush);
                        }

                        RenderPhysicalPageToDc(memDc, widthPx, heightPx, dpi, dpi, document, plan, physPage, drawPaperBorder, qrBgra);
                        _ = GdiFlush();

                        var pixels = new byte[widthPx * heightPx * 4];
                        Marshal.Copy(bitsPtr, pixels, 0, pixels.Length);
                        // 强制 Alpha 通道为 255（GDI 绘制会清零 alpha 字节）
                        for (var i = 3; i < pixels.Length; i += 4)
                        {
                            pixels[i] = 255;
                        }
                        return new BgraBitmapData(widthPx, heightPx, pixels);
                    }
                    finally
                    {
                        _ = SelectObject(memDc, oldBmp);
                    }
                }
                finally
                {
                    _ = DeleteObject(hBitmap);
                }
            }
            finally
            {
                _ = DeleteDC(memDc);
            }
        }
        finally
        {
            _ = ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static void RenderPhysicalPageToDc(
        IntPtr hdc, int pageWidth, int pageHeight, int dpiX, int dpiY,
        DeliveryPrintDocument document, DeliveryPrintPlan plan, DeliveryPhysicalPage physPage,
        bool drawPaperBorder, BgraBitmapData? qrBgra)
    {
        if (plan.Spec.TwoUpOnA4)
        {
            var halfH = pageHeight / 2;
            DrawDeliverySlotToDc(hdc, 0, 0, pageWidth, halfH, dpiX, dpiY, document, plan, physPage.Top, qrBgra);

            var dashPen = CreatePen(PS_DASH, Math.Max(1, dpiY / 150), Rgb(107, 114, 128));
            if (dashPen != IntPtr.Zero)
            {
                var oldPen = SelectObject(hdc, dashPen);
                _ = MoveToEx(hdc, MmToPx(7, dpiX), halfH, IntPtr.Zero);
                _ = LineTo(hdc, pageWidth - MmToPx(7, dpiX), halfH);
                _ = SelectObject(hdc, oldPen);
                _ = DeleteObject(dashPen);
            }

            var tagW = MmToPx(28, dpiX);
            var tagH = PtToPx(11, dpiY);
            var tagLeft = pageWidth - MmToPx(7, dpiX) - tagW;
            var tagRect = new RECT { Left = tagLeft, Top = halfH - tagH / 2, Right = tagLeft + tagW, Bottom = halfH + tagH / 2 };
            var whiteBrush = CreateSolidBrush(Rgb(255, 255, 255));
            if (whiteBrush != IntPtr.Zero)
            {
                _ = FillRect(hdc, ref tagRect, whiteBrush);
                _ = DeleteObject(whiteBrush);
            }
            DrawBoxText(hdc, dpiY, tagRect.Left, tagRect.Top, tagRect.Right, tagRect.Bottom, "沿虚线裁开", 7, FW_NORMAL, Rgb(107, 114, 128), DT_CENTER | DT_VCENTER | DT_SINGLELINE);

            if (physPage.Bottom is not null)
            {
                DrawDeliverySlotToDc(hdc, 0, halfH, pageWidth, pageHeight - halfH, dpiX, dpiY, document, plan, physPage.Bottom, qrBgra);
            }
        }
        else
        {
            DrawDeliverySlotToDc(hdc, 0, 0, pageWidth, pageHeight, dpiX, dpiY, document, plan, physPage.Top, qrBgra);
        }

        if (drawPaperBorder)
        {
            var borderPen = CreatePen(PS_SOLID, 1, Rgb(180, 186, 196));
            if (borderPen != IntPtr.Zero)
            {
                var oldPen = SelectObject(hdc, borderPen);
                _ = MoveToEx(hdc, 0, 0, IntPtr.Zero);
                _ = LineTo(hdc, pageWidth - 1, 0);
                _ = LineTo(hdc, pageWidth - 1, pageHeight - 1);
                _ = LineTo(hdc, 0, pageHeight - 1);
                _ = LineTo(hdc, 0, 0);
                _ = SelectObject(hdc, oldPen);
                _ = DeleteObject(borderPen);
            }
        }
    }

    private static void DrawDeliverySlotToDc(
        IntPtr hdc, int slotX, int slotY, int slotW, int slotH, int dpiX, int dpiY,
        DeliveryPrintDocument document, DeliveryPrintPlan plan, DeliverySheetPage sheet, BgraBitmapData? qrBgra)
    {
        var order = document.Order;
        var marginX = MmToPx(7, dpiX);
        var marginY = MmToPx(5.5, dpiY);
        if (marginX * 4 > slotW) marginX = slotW / 24;
        if (marginY * 4 > slotH) marginY = slotH / 24;

        var left = slotX + marginX;
        var right = slotX + slotW - marginX;
        var top = slotY + marginY;
        var bottom = slotY + slotH - marginY;
        var totalWidth = right - left;
        var y = top;

        var refWidthPx = MmToPx(plan.Spec.ContentWidthMm - 14, dpiX);
        var fontScale = 1.0;
        if (refWidthPx > 0 && totalWidth < refWidthPx)
        {
            fontScale = Math.Max(0.72, (double)totalWidth / refWidthPx);
        }

        int PtPx(double pt) => (int)Math.Round(pt * fontScale * dpiY / 72.0);
        int ScaledPt(double pt) => Math.Max(6, (int)Math.Round(pt * fontScale));

        var headerTop = y;
        var qrSize = MmToPx(20 * fontScale, dpiX);
        var qrBoxWidth = qrSize + MmToPx(4, dpiX);
        var textRight = right - qrBoxWidth - MmToPx(2.5, dpiX);
        if (textRight < left + totalWidth / 2) textRight = right;

        var inkDark = Rgb(17, 24, 39);
        var inkMuted = Rgb(55, 65, 81);

        if (!string.IsNullOrWhiteSpace(document.CompanyName))
        {
            var h = PtPx(15);
            DrawBoxText(hdc, dpiY, left, y, textRight, y + h, document.CompanyName.Trim(), ScaledPt(11.5), FW_BOLD, inkDark, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            y += h + PtPx(1);
        }

        var titleH = PtPx(19);
        var titleW = MmToPx(34 * fontScale, dpiX);
        DrawBoxText(hdc, dpiY, left, y, left + titleW, y + titleH, "送 货 单", ScaledPt(15), FW_BOLD, inkDark, DT_LEFT | DT_VCENTER | DT_SINGLELINE);

        var tagLeft = left + titleW + MmToPx(2, dpiX);
        var tagText = sheet.TotalPages > 1 ? $"{sheet.CopyLabel} · 第{sheet.PageNumber}/{sheet.TotalPages}页" : sheet.CopyLabel;
        var tagW = Math.Min(MmToPx(56 * fontScale, dpiX), textRight - tagLeft);
        if (tagW > MmToPx(16, dpiX))
        {
            var tagTop = y + PtPx(2.5);
            var tagBottom = y + titleH - PtPx(2);
            var tagPen = CreatePen(PS_SOLID, Math.Max(1, dpiY / 200), inkMuted);
            if (tagPen != IntPtr.Zero)
            {
                var oldPen = SelectObject(hdc, tagPen);
                DrawRectOutline(hdc, tagLeft, tagTop, tagLeft + tagW, tagBottom);
                _ = SelectObject(hdc, oldPen);
                _ = DeleteObject(tagPen);
            }
            DrawBoxText(hdc, dpiY, tagLeft + MmToPx(1.5, dpiX), tagTop, tagLeft + tagW - MmToPx(1.5, dpiX), tagBottom, tagText, ScaledPt(8.5), FW_BOLD, inkDark, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        }
        y += titleH + PtPx(1.5);

        var tipH = PtPx(11);
        DrawBoxText(hdc, dpiY, left, y, textRight, y + tipH, "【系统已建单】App 扫码可查询本单与办理签收；财务请在【待核价】核验，切勿重复补录。", ScaledPt(7.5), FW_NORMAL, inkMuted, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        y += tipH + PtPx(1.5);

        var signSpec = DeliverySignLayout.ForPaper(plan.Spec);
        var isPortrait = plan.Spec.ContentWidthMm < DeliverySignLayout.PortraitWidthThresholdMm;
        var depDate = BeijingTime.FormatDate(DeliveryPrintPlanner.ResolveOutboundDateUnix(order));
        var metaH = PtPx(12.5);
        var metaFontPt = ScaledPt(8.8);
        var metaSep = isPortrait ? "  " : "    ";
        var meta1 = $"单号：{order.Code}{metaSep}类型：{order.Type}{metaSep}{DeliveryPrintLabels.OutboundDate}：{depDate}";
        if (MeasureBoxTextWidth(hdc, dpiY, meta1, metaFontPt, FW_BOLD) <= textRight - left)
        {
            DrawBoxText(hdc, dpiY, left, y, textRight, y + metaH, meta1, metaFontPt, FW_BOLD, inkDark, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            y += metaH + PtPx(1);
        }
        else
        {
            var metaLine1 = $"单号：{order.Code}{metaSep}类型：{order.Type}";
            var metaLine2 = $"{DeliveryPrintLabels.OutboundDate}：{depDate}";
            DrawBoxText(hdc, dpiY, left, y, textRight, y + metaH, metaLine1, metaFontPt, FW_BOLD, inkDark, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            y += metaH + PtPx(0.8);
            DrawBoxText(hdc, dpiY, left, y, textRight, y + metaH, metaLine2, metaFontPt, FW_BOLD, inkDark, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            y += metaH + PtPx(1);
        }

        var customerLabel = string.IsNullOrWhiteSpace(order.CustomerName) ? "-" : order.CustomerName.Trim();
        DrawBoxText(hdc, dpiY, left, y, textRight, y + metaH, $"客户：{customerLabel}", ScaledPt(8.8), FW_NORMAL, inkDark, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        y += metaH + PtPx(2);

        if (qrBgra is not null)
        {
            var qrLeft = right - qrSize;
            DrawBgraToDc(hdc, qrBgra, qrLeft, headerTop, qrSize, qrSize);
            var cap1Top = headerTop + qrSize + PtPx(1);
            var cap1H = PtPx(9.5);
            DrawBoxText(hdc, dpiY, qrLeft - MmToPx(2.5, dpiX), cap1Top, right, cap1Top + cap1H, "App 扫码查单 / 签收", ScaledPt(6.5), FW_BOLD, inkDark, DT_CENTER | DT_SINGLELINE);
            var cap2Top = cap1Top + cap1H;
            var cap2H = PtPx(9);
            DrawBoxText(hdc, dpiY, qrLeft - MmToPx(3, dpiX), cap2Top, right, cap2Top + cap2H, order.Code, ScaledPt(6.5), FW_NORMAL, inkMuted, DT_CENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            var qrBottom = cap2Top + cap2H + PtPx(1);
            if (qrBottom > y) y = qrBottom;
        }

        var headerPen = CreatePen(PS_SOLID, Math.Max(1, dpiY / 120), inkDark);
        if (headerPen != IntPtr.Zero)
        {
            var oldPen = SelectObject(hdc, headerPen);
            _ = MoveToEx(hdc, left, y, IntPtr.Zero);
            _ = LineTo(hdc, right, y);
            _ = SelectObject(hdc, oldPen);
            _ = DeleteObject(headerPen);
        }
        y += MmToPx(2, dpiY);

        var footerNoteH = PtPx(12.5);
        var footerSignRowH = PtPx(15.0);
        var footerGap = PtPx(4.5);
        var footerRowGap = PtPx(5.0);
        var footerTopPad = MmToPx(2.0, dpiY);
        var footerContentH = footerNoteH + PtPx(1) + footerGap + footerSignRowH + footerRowGap + footerSignRowH;
        var footerHeight = footerTopPad + footerContentH;
        var tableBottomLimit = bottom - footerHeight;

        var columns = DeliveryTableColumns.Default;
        var colTitles = columns.Select(c => c.Title).ToArray();
        var colLeft = new int[columns.Count];
        var colRight = new int[columns.Count];
        var curX = left;
        for (var i = 0; i < columns.Count; i++)
        {
            colLeft[i] = curX;
            if (i == columns.Count - 1)
            {
                colRight[i] = right;
            }
            else
            {
                curX += totalWidth * columns[i].WidthPercent / 100;
                colRight[i] = curX;
            }
        }

        var headerRowH = PtPx(16);
        var bodyRowH = PtPx(15.5);
        var summaryRowH = PtPx(15.5);
        var availForTable = tableBottomLimit - y;
        var neededTableH = headerRowH + sheet.Items.Count * bodyRowH + summaryRowH;
        if (neededTableH > availForTable && availForTable > 0 && sheet.Items.Count > 0)
        {
            var ratio = Math.Max(0.65, (double)availForTable / neededTableH);
            headerRowH = (int)Math.Round(headerRowH * ratio);
            bodyRowH = (int)Math.Round(bodyRowH * ratio);
            summaryRowH = (int)Math.Round(summaryRowH * ratio);
        }

        var gridPen = CreatePen(PS_SOLID, Math.Max(1, dpiY / 220), Rgb(31, 41, 55));
        var headerFill = CreateSolidBrush(Rgb(243, 244, 246));
        var summaryFill = CreateSolidBrush(Rgb(249, 250, 251));

        try
        {
            var cellPad = MmToPx(1.2, dpiX);
            var centerPad = MmToPx(0.4, dpiX);

            void DrawRow(string[] cells, int rowH, bool bold, uint[] aligns, IntPtr fill)
            {
                var rowTop = y;
                var rowBottom = rowTop + rowH;
                if (fill != IntPtr.Zero)
                {
                    var bg = new RECT { Left = left, Top = rowTop, Right = right, Bottom = rowBottom };
                    _ = FillRect(hdc, ref bg, fill);
                }
                if (gridPen != IntPtr.Zero)
                {
                    var oldPen = SelectObject(hdc, gridPen);
                    for (var i = 0; i < cells.Length; i++)
                    {
                        DrawRectOutline(hdc, colLeft[i], rowTop, colRight[i], rowBottom);
                    }
                    _ = SelectObject(hdc, oldPen);
                }

                var weight = bold ? FW_BOLD : FW_NORMAL;
                for (var i = 0; i < cells.Length; i++)
                {
                    var pad = aligns[i] == DT_CENTER ? centerPad : cellPad;
                    var fmt = aligns[i] | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS;
                    DrawBoxText(hdc, dpiY, colLeft[i] + pad, rowTop, colRight[i] - pad, rowBottom, cells[i], ScaledPt(8.5), weight, inkDark, fmt);
                }
                y = rowBottom;
            }

            uint[] centerAll = [DT_CENTER, DT_CENTER, DT_CENTER, DT_CENTER, DT_CENTER, DT_CENTER, DT_CENTER, DT_CENTER];
            uint[] bodyAlign = [DT_CENTER, DT_LEFT, DT_LEFT, DT_LEFT, DT_CENTER, DT_RIGHT, DT_CENTER, DT_LEFT];

            DrawRow(colTitles, headerRowH, bold: true, centerAll, headerFill);
            for (var idx = 0; idx < sheet.Items.Count; idx++)
            {
                var m = sheet.Items[idx];
                DrawRow(
                [
                    (sheet.StartIndex + idx).ToString(CultureInfo.InvariantCulture),
                    m.Name,
                    m.Model,
                    m.Specification,
                    m.Unit,
                    FormatCompactDecimal(m.Quantity),
                    string.Empty,
                    string.Empty
                ], bodyRowH, bold: false, bodyAlign, IntPtr.Zero);
            }

            var sumTop = y;
            var sumBottom = sumTop + summaryRowH;
            if (summaryFill != IntPtr.Zero)
            {
                var bg = new RECT { Left = left, Top = sumTop, Right = right, Bottom = sumBottom };
                _ = FillRect(hdc, ref bg, summaryFill);
            }
            if (gridPen != IntPtr.Zero)
            {
                var oldPen = SelectObject(hdc, gridPen);
                if (sheet.IsLastPage)
                {
                    DrawRectOutline(hdc, colLeft[0], sumTop, colRight[4], sumBottom);
                    DrawRectOutline(hdc, colLeft[5], sumTop, colRight[5], sumBottom);
                    DrawRectOutline(hdc, colLeft[6], sumTop, colRight[7], sumBottom);
                }
                else
                {
                    DrawRectOutline(hdc, left, sumTop, right, sumBottom);
                }
                _ = SelectObject(hdc, oldPen);
            }

            if (sheet.IsLastPage)
            {
                DrawBoxText(hdc, dpiY, colLeft[0] + cellPad, sumTop, colRight[4] - cellPad, sumBottom, $"合计（共 {plan.TotalItems} 项）", ScaledPt(8.5), FW_BOLD, inkDark, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);
                DrawBoxText(hdc, dpiY, colLeft[5] + cellPad, sumTop, colRight[5] - cellPad, sumBottom, FormatCompactDecimal(Math.Round(plan.TotalQuantity, 3)), ScaledPt(8.5), FW_BOLD, inkDark, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);
            }
            else
            {
                var contText = $"本页小计 {sheet.Items.Count} 项（接下页 · 第 {sheet.PageNumber}/{sheet.TotalPages} 页）";
                DrawBoxText(hdc, dpiY, left + cellPad, sumTop, right - cellPad, sumBottom, contText, ScaledPt(8.5), FW_BOLD, inkDark, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);
            }
            y = sumBottom;

            var footerY = Math.Max(tableBottomLimit + footerTopPad, y + footerTopPad);
            var noteText = "备注 / 现场改动说明：" + (order.Remark ?? string.Empty).Trim();
            DrawBoxText(hdc, dpiY, left, footerY, right, footerY + footerNoteH, noteText, ScaledPt(8.5), FW_NORMAL, inkDark, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);

            var noteLineY = footerY + footerNoteH + PtPx(1);
            if (gridPen != IntPtr.Zero)
            {
                var oldPen = SelectObject(hdc, gridPen);
                _ = MoveToEx(hdc, left, noteLineY, IntPtr.Zero);
                _ = LineTo(hdc, right, noteLineY);
                _ = SelectObject(hdc, oldPen);
            }

            var signFontPt = ScaledPt(8.5);
            var signRow1Top = noteLineY + footerGap;
            var signRow1Bottom = signRow1Top + footerSignRowH;
            var signRow2Top = signRow1Bottom + footerRowGap;
            var signRow2Bottom = signRow2Top + footerSignRowH;

            var colGapPx = MmToPx(signSpec.ColumnGapMm * fontScale, dpiX);
            var rightColPx = Math.Min(MmToPx(signSpec.RightColWidthMm * fontScale, dpiX), totalWidth * 56 / 100);
            var rightColLeft = right - rightColPx;
            var leftColRight = Math.Max(left + MmToPx(28 * fontScale, dpiX), rightColLeft - colGapPx);

            var signLinePen = CreatePen(PS_SOLID, Math.Max(1, dpiY / 180), inkDark);
            try
            {
                DrawLabeledUnderlineField(hdc, dpiY, signLinePen, left, leftColRight, signRow1Top, signRow1Bottom, $"{DeliveryPrintLabels.Sender}：", signFontPt, inkDark);
                DrawLabeledUnderlineField(hdc, dpiY, signLinePen, rightColLeft, right, signRow1Top, signRow1Bottom, $"{DeliveryPrintLabels.Deliverer}：", signFontPt, inkDark);
                DrawLabeledUnderlineField(hdc, dpiY, signLinePen, left, leftColRight, signRow2Top, signRow2Bottom, $"{DeliveryPrintLabels.CustomerSign}：", signFontPt, inkDark);
                DrawReceiptDateField(hdc, dpiX, dpiY, signLinePen, rightColLeft, right, signRow2Top, signRow2Bottom, signFontPt, fontScale, signSpec, inkDark);
            }
            finally
            {
                if (signLinePen != IntPtr.Zero) _ = DeleteObject(signLinePen);
            }
        }
        finally
        {
            if (gridPen != IntPtr.Zero) _ = DeleteObject(gridPen);
            if (headerFill != IntPtr.Zero) _ = DeleteObject(headerFill);
            if (summaryFill != IntPtr.Zero) _ = DeleteObject(summaryFill);
        }
    }

    private static void DrawRectOutline(IntPtr hdc, int left, int top, int right, int bottom)
    {
        _ = MoveToEx(hdc, left, top, IntPtr.Zero);
        _ = LineTo(hdc, right, top);
        _ = LineTo(hdc, right, bottom);
        _ = LineTo(hdc, left, bottom);
        _ = LineTo(hdc, left, top);
    }

    private static int ComputeBaselineUnderlineY(int dpiY, int rowTop, int rowBottom, int pointSize)
    {
        var textH = PtToPx(pointSize, dpiY);
        var textBottom = rowTop + (rowBottom - rowTop + textH) / 2;
        return Math.Clamp(textBottom - Math.Max(1, PtToPx(1, dpiY)), rowTop + 1, rowBottom - 1);
    }

    private static void DrawHorizontalLine(IntPtr hdc, IntPtr pen, int x1, int x2, int y)
    {
        if (pen == IntPtr.Zero || x2 <= x1)
        {
            return;
        }
        var oldPen = SelectObject(hdc, pen);
        _ = MoveToEx(hdc, x1, y, IntPtr.Zero);
        _ = LineTo(hdc, x2, y);
        _ = SelectObject(hdc, oldPen);
    }

    private static void DrawLabeledUnderlineField(
        IntPtr hdc, int dpiY, IntPtr linePen,
        int xLeft, int xRight, int rowTop, int rowBottom,
        string label, int pointSize, uint inkColor)
    {
        if (xRight <= xLeft) return;
        var labelW = MeasureBoxTextWidth(hdc, dpiY, label, pointSize, FW_BOLD);
        var labelRight = Math.Min(xRight, xLeft + labelW + 2);
        DrawBoxText(hdc, dpiY, xLeft, rowTop, labelRight, rowBottom, label, pointSize, FW_BOLD, inkColor, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
        var lineStart = xLeft + labelW;
        if (xRight - lineStart > 4)
        {
            var lineY = ComputeBaselineUnderlineY(dpiY, rowTop, rowBottom, pointSize);
            DrawHorizontalLine(hdc, linePen, lineStart, xRight, lineY);
        }
    }

    private static void DrawReceiptDateField(
        IntPtr hdc, int dpiX, int dpiY, IntPtr linePen,
        int xLeft, int xRight, int rowTop, int rowBottom,
        int pointSize, double fontScale, DeliverySignLayoutSpec signSpec, uint inkColor)
    {
        if (xRight <= xLeft) return;
        var label = $"{DeliveryPrintLabels.ReceiptDate}：";
        var labelW = MeasureBoxTextWidth(hdc, dpiY, label, pointSize, FW_BOLD);
        var yearUnitW = MeasureBoxTextWidth(hdc, dpiY, "年", pointSize, FW_BOLD);
        var monthUnitW = MeasureBoxTextWidth(hdc, dpiY, "月", pointSize, FW_BOLD);
        var dayUnitW = MeasureBoxTextWidth(hdc, dpiY, "日", pointSize, FW_BOLD);
        var unitPad = Math.Max(1, MmToPx(0.8 * fontScale, dpiX));

        var yearSlotW = yearUnitW + unitPad * 2;
        var monthSlotW = monthUnitW + unitPad * 2;
        var daySlotW = dayUnitW + unitPad;
        var fixedW = labelW + yearSlotW + monthSlotW + daySlotW;
        var availBlanksW = Math.Max(MmToPx(18 * fontScale, dpiX), (xRight - xLeft) - fixedW);
        var blanks = DeliverySignLayout.ComputeDateBlankWidthsPx(availBlanksW, signSpec);
        var lineY = ComputeBaselineUnderlineY(dpiY, rowTop, rowBottom, pointSize);

        var cx = xLeft;
        DrawBoxText(hdc, dpiY, cx, rowTop, Math.Min(xRight, cx + labelW + 2), rowBottom, label, pointSize, FW_BOLD, inkColor, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
        cx += labelW;

        DrawHorizontalLine(hdc, linePen, cx, Math.Min(xRight, cx + blanks.YearWidthPx), lineY);
        cx += blanks.YearWidthPx;

        DrawBoxText(hdc, dpiY, cx, rowTop, Math.Min(xRight, cx + yearSlotW), rowBottom, "年", pointSize, FW_BOLD, inkColor, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        cx += yearSlotW;

        DrawHorizontalLine(hdc, linePen, cx, Math.Min(xRight, cx + blanks.MonthWidthPx), lineY);
        cx += blanks.MonthWidthPx;

        DrawBoxText(hdc, dpiY, cx, rowTop, Math.Min(xRight, cx + monthSlotW), rowBottom, "月", pointSize, FW_BOLD, inkColor, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        cx += monthSlotW;

        var dayLineEnd = Math.Max(cx, xRight - daySlotW);
        DrawHorizontalLine(hdc, linePen, cx, dayLineEnd, lineY);
        DrawBoxText(hdc, dpiY, dayLineEnd, rowTop, xRight, rowBottom, "日", pointSize, FW_BOLD, inkColor, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);
    }

    private static int MeasureBoxTextWidth(IntPtr hdc, int dpiY, string text, int pointSize, int weight)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }
        var height = -PtToPx(pointSize, dpiY);
        var font = CreateFontW(height, 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH, "Microsoft YaHei UI");
        var oldFont = font != IntPtr.Zero ? SelectObject(hdc, font) : IntPtr.Zero;
        try
        {
            var rect = new RECT { Left = 0, Top = 0, Right = 0, Bottom = 0 };
            _ = DrawTextW(hdc, text, -1, ref rect, DT_SINGLELINE | DT_NOPREFIX | DT_CALCRECT);
            return Math.Max(0, rect.Right - rect.Left);
        }
        finally
        {
            if (oldFont != IntPtr.Zero) _ = SelectObject(hdc, oldFont);
            if (font != IntPtr.Zero) _ = DeleteObject(font);
        }
    }

    private static void DrawBoxText(IntPtr hdc, int dpiY, int left, int top, int right, int bottom, string text, int pointSize, int weight, uint color, uint format)
    {
        if (string.IsNullOrEmpty(text) || right <= left || bottom <= top)
        {
            return;
        }
        var height = -PtToPx(pointSize, dpiY);
        var font = CreateFontW(height, 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH, "Microsoft YaHei UI");
        var oldFont = font != IntPtr.Zero ? SelectObject(hdc, font) : IntPtr.Zero;
        try
        {
            _ = SetBkMode(hdc, TRANSPARENT);
            _ = SetTextColor(hdc, color);
            var rect = new RECT { Left = left, Top = top, Right = right, Bottom = bottom };
            _ = DrawTextW(hdc, text, -1, ref rect, format | DT_NOPREFIX);
        }
        finally
        {
            if (oldFont != IntPtr.Zero) _ = SelectObject(hdc, oldFont);
            if (font != IntPtr.Zero) _ = DeleteObject(font);
        }
    }

    private static void DrawBgraToDc(IntPtr hdc, BgraBitmapData bgra, int destX, int destY, int destW, int destH)
    {
        if (bgra.Width <= 0 || bgra.Height <= 0 || destW <= 0 || destH <= 0)
        {
            return;
        }
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = bgra.Width,
            biHeight = -bgra.Height, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BI_RGB,
            biSizeImage = (uint)bgra.Pixels.Length
        };
        _ = SetStretchBltMode(hdc, HALFTONE);
        unsafe
        {
            fixed (byte* ptr = bgra.Pixels)
            {
                _ = StretchDIBits(hdc, destX, destY, destW, destH, 0, 0, bgra.Width, bgra.Height, (IntPtr)ptr, ref bmi, DIB_RGB_COLORS, SRCCOPY);
            }
        }
    }

    private static uint Rgb(byte r, byte g, byte b) => (uint)(r | (g << 8) | (b << 16));
    private static int MmToPx(double mm, int dpi) => (int)Math.Round(mm * dpi / 25.4);
    private static int PtToPx(int pt, int dpiY) => (int)Math.Round(pt * dpiY / 72.0);
    private static string FormatCompactDecimal(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
