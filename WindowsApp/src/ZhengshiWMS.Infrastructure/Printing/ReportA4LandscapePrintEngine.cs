using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using ZhengshiWMS.Core.Printing;

namespace ZhengshiWMS.Infrastructure.Printing;

/// <summary>
/// 原生 Win32 GDI A4 横向多页报表排版、所见即所得预览与直打引擎（出库报表 / 入库报表共用）。
/// 支持重复表头、分组 RowSpan 垂直合并、组尾加粗分隔线、合计与人民币大写行及底部签字栏。
/// </summary>
public static class ReportA4LandscapePrintEngine
{
    private const int PS_SOLID = 0;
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

    public static void PrintDirect(ReportPrintDocument document, string printerName, ReportPrintPlan plan, byte[]? devMode)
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
            var docInfo = new DOCINFOW
            {
                cbSize = Marshal.SizeOf<DOCINFOW>(),
                lpszDocName = string.IsNullOrWhiteSpace(document.DocumentJobName) ? "正时WMS对账报表" : document.DocumentJobName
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
                var needRotateFallback = pageWidth < pageHeight;

                foreach (var page in plan.Pages)
                {
                    if (StartPage(hdc) <= 0)
                    {
                        throw new InvalidOperationException("打印页初始化失败");
                    }

                    if (needRotateFallback)
                    {
                        var rendered = RenderPageToBgra(document, plan, page, dpi: 300, drawPaperBorder: false);
                        var rotated = DeliveryGdiPrintEngine.RotateBgra90Cw(rendered);
                        DrawBgraToDc(hdc, rotated, 0, 0, pageWidth, pageHeight);
                    }
                    else
                    {
                        RenderPageToDc(hdc, pageWidth, pageHeight, dpiX, dpiY, document, page, drawPaperBorder: false);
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

    public static BgraBitmapData RenderPreviewBgra(ReportPrintDocument document, ReportPrintPlan plan, int pageIndex, int dpi = 140)
    {
        if (plan.Pages.Count == 0)
        {
            throw new InvalidOperationException("没有可预览的报表页面");
        }
        var clamped = Math.Clamp(pageIndex, 0, plan.Pages.Count - 1);
        return RenderPageToBgra(document, plan, plan.Pages[clamped], dpi, drawPaperBorder: true);
    }

    public static BitmapSource RenderPreviewBitmapSource(ReportPrintDocument document, ReportPrintPlan plan, int pageIndex, int dpi = 140)
    {
        var bgra = RenderPreviewBgra(document, plan, pageIndex, dpi);
        return QrCodeHelper.CreateFrozenBitmapSource(bgra, dpi);
    }

    private static BgraBitmapData RenderPageToBgra(
        ReportPrintDocument document,
        ReportPrintPlan plan,
        ReportPrintPage page,
        int dpi,
        bool drawPaperBorder)
    {
        if (dpi <= 0) dpi = 140;
        var widthPx = (int)Math.Round(plan.PageWidthMm * dpi / 25.4);
        var heightPx = (int)Math.Round(plan.PageHeightMm * dpi / 25.4);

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

                        RenderPageToDc(memDc, widthPx, heightPx, dpi, dpi, document, page, drawPaperBorder);
                        _ = GdiFlush();

                        var pixels = new byte[widthPx * heightPx * 4];
                        Marshal.Copy(bitsPtr, pixels, 0, pixels.Length);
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

    private static void RenderPageToDc(
        IntPtr hdc, int pageWidth, int pageHeight, int dpiX, int dpiY,
        ReportPrintDocument doc, ReportPrintPage page, bool drawPaperBorder)
    {
        var marginX = MmToPx(10, dpiX);
        var marginY = MmToPx(8, dpiY);
        var left = marginX;
        var right = pageWidth - marginX;
        var top = marginY;
        var bottom = pageHeight - marginY;
        var totalW = right - left;
        var y = top;

        var inkDark = Rgb(17, 24, 39);
        var inkSub = Rgb(55, 65, 81);
        var gridColor = Rgb(55, 65, 81);

        // 1. 抬头：公司名（双下划线）+ 副标题
        var titleH = PtToPx(18, dpiY);
        DrawBoxText(hdc, dpiY, left, y, right, y + titleH, doc.CompanyTitle, 14, FW_BOLD, inkDark, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        y += titleH + MmToPx(0.8, dpiY);

        var underlineHalfW = Math.Min(totalW / 3, MmToPx(60, dpiX));
        var centerX = left + totalW / 2;
        var doublePen = CreatePen(PS_SOLID, Math.Max(1, dpiY / 180), inkDark);
        if (doublePen != IntPtr.Zero)
        {
            var oldPen = SelectObject(hdc, doublePen);
            _ = MoveToEx(hdc, centerX - underlineHalfW, y, IntPtr.Zero);
            _ = LineTo(hdc, centerX + underlineHalfW, y);
            var gap = Math.Max(2, dpiY / 75);
            _ = MoveToEx(hdc, centerX - underlineHalfW, y + gap, IntPtr.Zero);
            _ = LineTo(hdc, centerX + underlineHalfW, y + gap);
            _ = SelectObject(hdc, oldPen);
            _ = DeleteObject(doublePen);
            y += gap + MmToPx(1.5, dpiY);
        }

        var subH = PtToPx(13, dpiY);
        DrawBoxText(hdc, dpiY, left, y, right, y + subH, doc.ReportSubtitle, 9.5, FW_BOLD, inkSub, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        y += subH + MmToPx(2.0, dpiY);

        // 2. 三栏元信息行
        var metaH = PtToPx(12, dpiY);
        var thirdW = totalW / 3;
        DrawBoxText(hdc, dpiY, left, y, left + thirdW, y + metaH, doc.MetaLeft, 8.5, FW_BOLD, inkDark, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        DrawBoxText(hdc, dpiY, left + thirdW, y, left + thirdW * 2, y + metaH, doc.MetaCenter, 8.5, FW_NORMAL, inkDark, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        DrawBoxText(hdc, dpiY, left + thirdW * 2, y, right, y + metaH, doc.MetaRight, 8.5, FW_NORMAL, inkDark, DT_RIGHT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
        y += metaH + MmToPx(2.0, dpiY);

        // 3. 计算列宽像素坐标
        var cols = doc.Columns;
        var colCount = cols.Count;
        var colLeft = new int[colCount];
        var colRight = new int[colCount];
        var sumPct = cols.Sum(c => c.WidthPercent);
        if (sumPct <= 0) sumPct = 100.0;
        var cx = left;
        for (var i = 0; i < colCount; i++)
        {
            colLeft[i] = cx;
            if (i == colCount - 1)
            {
                colRight[i] = right;
            }
            else
            {
                cx += (int)Math.Round(totalW * (cols[i].WidthPercent / sumPct));
                colRight[i] = cx;
            }
        }

        // 4. 预留底部签字栏与页脚高度，自适应数据行高
        var footerSignH = PtToPx(14, dpiY);
        var pageNumH = PtToPx(10, dpiY);
        var footerReserve = (page.IsLastPage ? footerSignH + MmToPx(4.5, dpiY) : MmToPx(2, dpiY)) + pageNumH + MmToPx(2, dpiY);
        var tableBottomLimit = bottom - footerReserve;

        var headerRowH = PtToPx(16.5, dpiY);
        var totalRowH = page.IsLastPage ? PtToPx(18, dpiY) : 0;
        var defaultRowH = PtToPx(15, dpiY);
        var rowCount = Math.Max(1, page.Rows.Count);
        var availBodyH = tableBottomLimit - y - headerRowH - totalRowH;
        var bodyRowH = defaultRowH;
        if (availBodyH > 0 && rowCount * bodyRowH > availBodyH)
        {
            bodyRowH = Math.Max(PtToPx(10.5, dpiY), availBodyH / rowCount);
        }

        var thinPen = CreatePen(PS_SOLID, Math.Max(1, dpiY / 220), gridColor);
        var thickPen = CreatePen(PS_SOLID, Math.Max(2, dpiY / 110), inkDark);
        var headerFill = CreateSolidBrush(Rgb(243, 244, 246));
        var totalFill = CreateSolidBrush(Rgb(243, 244, 246));
        var padX = MmToPx(1.0, dpiX);

        try
        {
            // 4.1 绘制表头
            var headTop = y;
            var headBottom = headTop + headerRowH;
            if (headerFill != IntPtr.Zero)
            {
                var bg = new RECT { Left = left, Top = headTop, Right = right, Bottom = headBottom };
                _ = FillRect(hdc, ref bg, headerFill);
            }
            if (thinPen != IntPtr.Zero)
            {
                var oldPen = SelectObject(hdc, thinPen);
                for (var c = 0; c < colCount; c++)
                {
                    DrawRectOutline(hdc, colLeft[c], headTop, colRight[c], headBottom);
                }
                _ = SelectObject(hdc, oldPen);
            }
            for (var c = 0; c < colCount; c++)
            {
                DrawBoxText(hdc, dpiY, colLeft[c] + padX, headTop, colRight[c] - padX, headBottom, cols[c].Header, 8.2, FW_BOLD, inkDark, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            }
            y = headBottom;

            // 4.2 绘制数据行（支持 RowSpan 纵合并与组尾粗线）
            var bodyTop = y;
            for (var r = 0; r < page.Rows.Count; r++)
            {
                var row = page.Rows[r];
                var rowTop = bodyTop + r * bodyRowH;
                var rowBottom = rowTop + bodyRowH;

                for (var c = 0; c < colCount; c++)
                {
                    var cell = c < row.Cells.Count ? row.Cells[c] : new ReportPrintCell(string.Empty);
                    if (cell.IsCoveredBySpan)
                    {
                        continue;
                    }

                    var span = Math.Clamp(cell.RowSpan, 1, page.Rows.Count - r);
                    var cellBottom = bodyTop + (r + span) * bodyRowH;

                    if (thinPen != IntPtr.Zero)
                    {
                        var oldPen = SelectObject(hdc, thinPen);
                        DrawRectOutline(hdc, colLeft[c], rowTop, colRight[c], cellBottom);
                        _ = SelectObject(hdc, oldPen);
                    }

                    var align = cell.AlignOverride ?? cols[c].Align;
                    var fmt = ToDtAlign(align) | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS;
                    DrawBoxText(
                        hdc, dpiY,
                        colLeft[c] + padX, rowTop, colRight[c] - padX, cellBottom,
                        cell.Text, 8.0, cell.Bold ? FW_BOLD : FW_NORMAL, inkDark, fmt);
                }

                if (row.IsGroupEnd && thickPen != IntPtr.Zero)
                {
                    var oldPen = SelectObject(hdc, thickPen);
                    _ = MoveToEx(hdc, left, rowBottom, IntPtr.Zero);
                    _ = LineTo(hdc, right, rowBottom);
                    _ = SelectObject(hdc, oldPen);
                }
            }

            y = bodyTop + page.Rows.Count * bodyRowH;

            // 4.3 末页总计行（自适应含金额 12/13 列及无价格 9 列布局）
            if (page.IsLastPage && colCount >= 5)
            {
                var hasAmount = !string.IsNullOrWhiteSpace(doc.TotalAmountText) && colCount >= 6;
                var sumTop = y;
                var sumBottom = sumTop + totalRowH;
                if (totalFill != IntPtr.Zero)
                {
                    var bg = new RECT { Left = left, Top = sumTop, Right = right, Bottom = sumBottom };
                    _ = FillRect(hdc, ref bg, totalFill);
                }

                var wordsEndCol = hasAmount ? colCount - 5 : colCount - 3;
                var qtyStartCol = wordsEndCol + 1;
                var qtyEndCol = hasAmount ? colCount - 3 : colCount - 1;

                if (thinPen != IntPtr.Zero)
                {
                    var oldPen = SelectObject(hdc, thinPen);
                    DrawRectOutline(hdc, colLeft[0], sumTop, colRight[0], sumBottom);
                    DrawRectOutline(hdc, colLeft[1], sumTop, colRight[wordsEndCol], sumBottom);
                    DrawRectOutline(hdc, colLeft[qtyStartCol], sumTop, colRight[qtyEndCol], sumBottom);
                    if (hasAmount)
                    {
                        DrawRectOutline(hdc, colLeft[colCount - 2], sumTop, colRight[colCount - 1], sumBottom);
                    }
                    _ = SelectObject(hdc, oldPen);
                }
                if (thickPen != IntPtr.Zero)
                {
                    var oldPen = SelectObject(hdc, thickPen);
                    _ = MoveToEx(hdc, left, sumTop, IntPtr.Zero);
                    _ = LineTo(hdc, right, sumTop);
                    _ = MoveToEx(hdc, left, sumBottom, IntPtr.Zero);
                    _ = LineTo(hdc, right, sumBottom);
                    _ = SelectObject(hdc, oldPen);
                }

                DrawBoxText(hdc, dpiY, colLeft[0] + padX, sumTop, colRight[0] - padX, sumBottom, doc.TotalLabel, 8.5, FW_BOLD, inkDark, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
                DrawBoxText(hdc, dpiY, colLeft[1] + padX, sumTop, colRight[wordsEndCol] - padX, sumBottom, doc.TotalWordsText, 8.5, FW_BOLD, inkDark, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                DrawBoxText(hdc, dpiY, colLeft[qtyStartCol] + padX, sumTop, colRight[qtyEndCol] - padX, sumBottom, doc.TotalQuantityText, 8.5, FW_BOLD, inkDark, DT_RIGHT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                if (hasAmount)
                {
                    DrawBoxText(hdc, dpiY, colLeft[colCount - 2] + padX, sumTop, colRight[colCount - 1] - padX, sumBottom, doc.TotalAmountText, 8.5, FW_BOLD, inkDark, DT_RIGHT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                }
                y = sumBottom;

                // 签字栏
                var signTop = y + MmToPx(3.5, dpiY);
                DrawBoxText(hdc, dpiY, left, signTop, left + thirdW, signTop + footerSignH, doc.FooterLeft, 8.5, FW_NORMAL, inkDark, DT_LEFT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                DrawBoxText(hdc, dpiY, left + thirdW, signTop, left + thirdW * 2, signTop + footerSignH, doc.FooterCenter, 8.5, FW_BOLD, inkDark, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
                DrawBoxText(hdc, dpiY, left + thirdW * 2, signTop, right, signTop + footerSignH, doc.FooterRight, 8.5, FW_NORMAL, inkDark, DT_RIGHT | DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS);
            }

            // 5. 页码角标
            var pageFootText = page.IsLastPage
                ? $"第 {page.PageNumber} / {page.TotalPages} 页"
                : $"接下页 · 第 {page.PageNumber} / {page.TotalPages} 页";
            DrawBoxText(hdc, dpiY, left, bottom - pageNumH, right, bottom, pageFootText, 7.5, FW_NORMAL, inkSub, DT_RIGHT | DT_VCENTER | DT_SINGLELINE);

            if (drawPaperBorder)
            {
                var borderPen = CreatePen(PS_SOLID, 1, Rgb(180, 186, 196));
                if (borderPen != IntPtr.Zero)
                {
                    var oldPen = SelectObject(hdc, borderPen);
                    DrawRectOutline(hdc, 0, 0, pageWidth - 1, pageHeight - 1);
                    _ = SelectObject(hdc, oldPen);
                    _ = DeleteObject(borderPen);
                }
            }
        }
        finally
        {
            if (thinPen != IntPtr.Zero) _ = DeleteObject(thinPen);
            if (thickPen != IntPtr.Zero) _ = DeleteObject(thickPen);
            if (headerFill != IntPtr.Zero) _ = DeleteObject(headerFill);
            if (totalFill != IntPtr.Zero) _ = DeleteObject(totalFill);
        }
    }

    private static uint ToDtAlign(ReportCellAlign align) => align switch
    {
        ReportCellAlign.Center => DT_CENTER,
        ReportCellAlign.Right => DT_RIGHT,
        _ => DT_LEFT
    };

    private static void DrawRectOutline(IntPtr hdc, int left, int top, int right, int bottom)
    {
        _ = MoveToEx(hdc, left, top, IntPtr.Zero);
        _ = LineTo(hdc, right, top);
        _ = LineTo(hdc, right, bottom);
        _ = LineTo(hdc, left, bottom);
        _ = LineTo(hdc, left, top);
    }

    private static void DrawBoxText(IntPtr hdc, int dpiY, int left, int top, int right, int bottom, string text, double pointSize, int weight, uint color, uint format)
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
            biHeight = -bgra.Height,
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
    private static int PtToPx(double pt, int dpiY) => (int)Math.Round(pt * dpiY / 72.0);
}
