using System.Globalization;
using SkiaSharp;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Linux.Infrastructure.Printing;

/// <summary>
/// 基于 SkiaSharp 的跨平台送货单排版、1:1 所见即所得预览（PNG）与矢量 PDF 打印引擎：
/// 完整复刻 WindowsApp v3.7.1 A5R (210×148mm) / A5 纵向 / A4 一页两联排版与列宽比例（6/16/19/25/5/10/10/9%）。
/// </summary>
public static class SkiaDeliveryPrintEngine
{
    private const float PointsPerInch = 72f;
    private const float MmPerInch = 25.4f;

    private static readonly string[] PreferredCjkFamilies =
    [
        "Noto Sans CJK SC",
        "Source Han Sans SC",
        "Noto Sans SC",
        "WenQuanYi Micro Hei",
        "Microsoft YaHei UI",
        "Microsoft YaHei",
        "SimHei",
        "SimSun"
    ];

    private static readonly Lazy<(SKTypeface Regular, SKTypeface Bold)> CjkTypefaces = new(LoadCjkTypefaces);

    public static string ResolveCjkFontFamilyName()
        => CjkTypefaces.Value.Regular.FamilyName;

    internal static (SKTypeface Regular, SKTypeface Bold) GetCjkTypefaces()
        => CjkTypefaces.Value;

    public static byte[] RenderPreviewPng(DeliveryPrintDocument document, DeliveryPrintPlan plan, int pageIndex, int dpi = 150)
    {
        if (plan.PhysicalPages.Count == 0)
        {
            throw new InvalidOperationException("没有可预览的页面");
        }

        var safeDpi = Math.Clamp(dpi, 72, 600);
        var clamped = Math.Clamp(pageIndex, 0, plan.PhysicalPages.Count - 1);
        var physPage = plan.PhysicalPages[clamped];

        var widthPx = Math.Max(1, (int)Math.Round(plan.Spec.PageWidthMm * safeDpi / MmPerInch));
        var heightPx = Math.Max(1, (int)Math.Round(plan.Spec.PageHeightMm * safeDpi / MmPerInch));

        var info = new SKImageInfo(widthPx, heightPx, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info) ?? throw new InvalidOperationException("无法创建 SkiaSharp 离屏画布");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        // 统一在 PDF 点坐标（1 pt = 1/72 inch）下绘制，通过画布缩放无损适配任意预览 DPI
        var scale = safeDpi / PointsPerInch;
        var pageWidthPt = MmToPt((float)plan.Spec.PageWidthMm);
        var pageHeightPt = MmToPt((float)plan.Spec.PageHeightMm);

        using var qrBitmap = LinuxQrCodeHelper.DecodeQrBitmap(document.Order.Code, pixelsPerModule: 10);

        canvas.Save();
        canvas.Scale(scale, scale);
        RenderPhysicalPage(canvas, pageWidthPt, pageHeightPt, document, plan, physPage, drawPaperBorder: true, qrBitmap);
        canvas.Restore();

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 95);
        return data.ToArray();
    }

    public static byte[] RenderPdfBytes(DeliveryPrintDocument document, DeliveryPrintPlan plan, bool rotateLandscape90Cw = false)
    {
        if (plan.PhysicalPages.Count == 0)
        {
            throw new InvalidOperationException("没有可导出的页面");
        }

        using var ms = new MemoryStream();
        using var qrBitmap = LinuxQrCodeHelper.DecodeQrBitmap(document.Order.Code, pixelsPerModule: 10);

        var metadata = new SKDocumentPdfMetadata
        {
            Title = string.IsNullOrWhiteSpace(document.Order.Code) ? "正时 WMS 送货单" : $"送货单-{document.Order.Code.Trim()}",
            Creator = "正时 WMS Linux 客户端",
            Author = document.CompanyName
        };

        var contentW = MmToPt((float)plan.Spec.PageWidthMm);
        var contentH = MmToPt((float)plan.Spec.PageHeightMm);
        var shouldRotate = rotateLandscape90Cw && contentW > contentH;

        using (var pdf = SKDocument.CreatePdf(ms, metadata))
        {
            foreach (var physPage in plan.PhysicalPages)
            {
                var outW = shouldRotate ? contentH : contentW;
                var outH = shouldRotate ? contentW : contentH;
                using var canvas = pdf.BeginPage(outW, outH);
                canvas.Clear(SKColors.White);

                if (shouldRotate)
                {
                    canvas.Save();
                    canvas.Translate(outW, 0);
                    canvas.RotateDegrees(90);
                    RenderPhysicalPage(canvas, contentW, contentH, document, plan, physPage, drawPaperBorder: false, qrBitmap);
                    canvas.Restore();
                }
                else
                {
                    RenderPhysicalPage(canvas, contentW, contentH, document, plan, physPage, drawPaperBorder: false, qrBitmap);
                }

                pdf.EndPage();
            }

            pdf.Close();
        }

        return ms.ToArray();
    }

    public static void ExportPdf(string filePath, DeliveryPrintDocument document, DeliveryPrintPlan plan, bool rotateLandscape90Cw = false)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var bytes = RenderPdfBytes(document, plan, rotateLandscape90Cw);
        File.WriteAllBytes(filePath, bytes);
    }

    public static DeliveryPrintDocument CreateSampleDocument()
    {
        var items = new List<OutboundOrderMaterial>
        {
            new() { Name = "内六角圆柱头螺钉", Model = "GB/T70.1-M8×25", Specification = "12.9级 发黑 全牙", Unit = "个", Quantity = 500m },
            new() { Name = "法兰面防松螺母", Model = "DIN6923-M8", Specification = "8级 镀彩锌 带齿", Unit = "个", Quantity = 500m },
            new() { Name = "304不锈钢平垫圈", Model = "GB/T97.1-M8", Specification = "Φ8.4×16×1.6mm", Unit = "片", Quantity = 1000m },
            new() { Name = "高强度弹性垫圈", Model = "GB/T93-M8", Specification = "65Mn 达克罗", Unit = "片", Quantity = 1000m },
            new() { Name = "精密定位销", Model = "GB/T119.2-6×30", Specification = "GCr15 淬火磨削 m6", Unit = "支", Quantity = 120m },
        };

        var order = new OutboundOrderItem
        {
            Code = "CK20261231001",
            Type = "销售出库",
            Status = "已出库",
            CustomerName = "示例精密机械制造有限公司（Phase 0 验机样单）",
            OperatingEntityName = "昆山正时精密五金有限公司",
            DepartureTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Remark = "AlmaLinux 10 SkiaSharp + CUPS A5R (210×148mm) 渲染验证样单"
        };

        return new DeliveryPrintDocument(
            order,
            items,
            DeliveryPrintTitleResolver.Resolve(order, "正时 WMS"));
    }

    private static void RenderPhysicalPage(
        SKCanvas canvas,
        float pageW,
        float pageH,
        DeliveryPrintDocument document,
        DeliveryPrintPlan plan,
        DeliveryPhysicalPage physPage,
        bool drawPaperBorder,
        SKBitmap? qrBitmap)
    {
        if (plan.Spec.TwoUpOnA4)
        {
            var halfH = pageH / 2f;
            DrawDeliverySlot(canvas, 0, 0, pageW, halfH, document, plan, physPage.Top, qrBitmap);

            using (var dashPaint = new SKPaint
            {
                Color = new SKColor(107, 114, 128),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 0.7f,
                PathEffect = SKPathEffect.CreateDash([4f, 3f], 0),
                IsAntialias = true
            })
            {
                canvas.DrawLine(MmToPt(7), halfH, pageW - MmToPt(7), halfH, dashPaint);
            }

            var tagW = MmToPt(28);
            var tagH = 11f;
            var tagRect = new SKRect(pageW - MmToPt(7) - tagW, halfH - tagH / 2f, pageW - MmToPt(7), halfH + tagH / 2f);
            using (var whiteFill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill })
            {
                canvas.DrawRect(tagRect, whiteFill);
            }
            DrawBoxText(canvas, tagRect, "沿虚线裁开", 7f, bold: false, new SKColor(107, 114, 128), SKTextAlign.Center);

            if (physPage.Bottom is not null)
            {
                DrawDeliverySlot(canvas, 0, halfH, pageW, pageH - halfH, document, plan, physPage.Bottom, qrBitmap);
            }
        }
        else
        {
            DrawDeliverySlot(canvas, 0, 0, pageW, pageH, document, plan, physPage.Top, qrBitmap);
        }

        if (drawPaperBorder)
        {
            using var borderPaint = new SKPaint
            {
                Color = new SKColor(180, 186, 196),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 0.75f,
                IsAntialias = false
            };
            canvas.DrawRect(new SKRect(0.5f, 0.5f, pageW - 0.5f, pageH - 0.5f), borderPaint);
        }
    }

    private static void DrawDeliverySlot(
        SKCanvas canvas,
        float slotX,
        float slotY,
        float slotW,
        float slotH,
        DeliveryPrintDocument document,
        DeliveryPrintPlan plan,
        DeliverySheetPage sheet,
        SKBitmap? qrBitmap)
    {
        var order = document.Order;
        var marginX = MmToPt(7f);
        var marginY = MmToPt(5.5f);
        if (marginX * 4 > slotW) marginX = slotW / 24f;
        if (marginY * 4 > slotH) marginY = slotH / 24f;

        var left = slotX + marginX;
        var right = slotX + slotW - marginX;
        var top = slotY + marginY;
        var bottom = slotY + slotH - marginY;
        var totalWidth = right - left;
        var y = top;

        var refWidthPt = MmToPt((float)(plan.Spec.ContentWidthMm - 14.0));
        var fontScale = refWidthPt > 0 && totalWidth < refWidthPt
            ? Math.Max(0.72f, totalWidth / refWidthPt)
            : 1.0f;

        float S(float pt) => pt * fontScale;

        var headerTop = y;
        var qrSize = MmToPt(20f * fontScale);
        var qrBoxWidth = qrSize + MmToPt(4f);
        var textRight = right - qrBoxWidth - MmToPt(2.5f);
        if (textRight < left + totalWidth / 2f) textRight = right;

        var inkDark = new SKColor(17, 24, 39);
        var inkMuted = new SKColor(55, 65, 81);
        var gridColor = new SKColor(31, 41, 55);

        if (!string.IsNullOrWhiteSpace(document.CompanyName))
        {
            var h = S(15f);
            DrawBoxText(canvas, new SKRect(left, y, textRight, y + h), document.CompanyName.Trim(), S(11.5f), bold: true, inkDark, SKTextAlign.Left);
            y += h + S(1f);
        }

        var titleH = S(19f);
        var titleW = MmToPt(34f * fontScale);
        DrawBoxText(canvas, new SKRect(left, y, left + titleW, y + titleH), "送 货 单", S(15f), bold: true, inkDark, SKTextAlign.Left);

        var tagLeft = left + titleW + MmToPt(2f);
        var tagText = sheet.TotalPages > 1 ? $"{sheet.CopyLabel} · 第{sheet.PageNumber}/{sheet.TotalPages}页" : sheet.CopyLabel;
        var tagW = Math.Min(MmToPt(56f * fontScale), textRight - tagLeft);
        if (tagW > MmToPt(16f))
        {
            var tagRect = new SKRect(tagLeft, y + S(2.5f), tagLeft + tagW, y + titleH - S(2f));
            using var tagBorder = new SKPaint { Color = inkMuted, Style = SKPaintStyle.Stroke, StrokeWidth = 0.6f, IsAntialias = true };
            canvas.DrawRect(tagRect, tagBorder);
            var inner = new SKRect(tagRect.Left + MmToPt(1.5f), tagRect.Top, tagRect.Right - MmToPt(1.5f), tagRect.Bottom);
            DrawBoxText(canvas, inner, tagText, S(8.5f), bold: true, inkDark, SKTextAlign.Center);
        }
        y += titleH + S(1.5f);

        var tipH = S(11f);
        DrawBoxText(canvas, new SKRect(left, y, textRight, y + tipH), "【系统已建单】App 扫码可查询本单与办理签收；财务请在【待核价】核验，切勿重复补录。", S(7.3f), bold: false, inkMuted, SKTextAlign.Left);
        y += tipH + S(1.5f);

        var signSpec = DeliverySignLayout.ForPaper(plan.Spec);
        var isPortrait = plan.Spec.ContentWidthMm < DeliverySignLayout.PortraitWidthThresholdMm;
        var depDate = BeijingTime.FormatDate(DeliveryPrintPlanner.ResolveOutboundDateUnix(order));
        var metaH = S(12.5f);
        var metaFontPt = S(8.8f);
        var metaSep = isPortrait ? "  " : "    ";
        var meta1 = $"单号：{order.Code}{metaSep}类型：{order.Type}{metaSep}{DeliveryPrintLabels.OutboundDate}：{depDate}";
        if (MeasureTextWidth(meta1, metaFontPt, bold: true) <= textRight - left)
        {
            DrawBoxText(canvas, new SKRect(left, y, textRight, y + metaH), meta1, metaFontPt, bold: true, inkDark, SKTextAlign.Left);
            y += metaH + S(1f);
        }
        else
        {
            DrawBoxText(canvas, new SKRect(left, y, textRight, y + metaH), $"单号：{order.Code}{metaSep}类型：{order.Type}", metaFontPt, bold: true, inkDark, SKTextAlign.Left);
            y += metaH + S(0.8f);
            DrawBoxText(canvas, new SKRect(left, y, textRight, y + metaH), $"{DeliveryPrintLabels.OutboundDate}：{depDate}", metaFontPt, bold: true, inkDark, SKTextAlign.Left);
            y += metaH + S(1f);
        }

        var customerLabel = string.IsNullOrWhiteSpace(order.CustomerName) ? "-" : order.CustomerName.Trim();
        DrawBoxText(canvas, new SKRect(left, y, textRight, y + metaH), $"客户：{customerLabel}", S(8.8f), bold: false, inkDark, SKTextAlign.Left);
        y += metaH + S(2f);

        if (qrBitmap is not null)
        {
            var qrLeft = right - qrSize;
            var qrDest = new SKRect(qrLeft, headerTop, right, headerTop + qrSize);
            canvas.DrawBitmap(qrBitmap, qrDest);
            var cap1Top = headerTop + qrSize + S(1f);
            var cap1H = S(9.5f);
            DrawBoxText(canvas, new SKRect(qrLeft - MmToPt(2.5f), cap1Top, right, cap1Top + cap1H), "App 扫码查单 / 签收", S(6.5f), bold: true, inkDark, SKTextAlign.Center);
            var cap2Top = cap1Top + cap1H;
            var cap2H = S(9f);
            DrawBoxText(canvas, new SKRect(qrLeft - MmToPt(3f), cap2Top, right, cap2Top + cap2H), order.Code ?? string.Empty, S(6.5f), bold: false, inkMuted, SKTextAlign.Center);
            var qrBottom = cap2Top + cap2H + S(1f);
            if (qrBottom > y) y = qrBottom;
        }

        y += MmToPt(1.5f);

        var footerNoteH = S(12.5f);
        var footerSignRowH = S(16f);
        var footerGap = S(5.5f);
        var footerTopPad = MmToPt(2f);
        var footerHeight = footerTopPad + footerNoteH + S(1f) + footerGap + footerSignRowH;
        var tableBottomLimit = bottom - footerHeight;

        var columns = DeliveryTableColumns.Default;
        var colLeft = new float[columns.Count];
        var colRight = new float[columns.Count];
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
                curX += totalWidth * columns[i].WidthPercent / 100f;
                colRight[i] = curX;
            }
        }

        var headerRowH = S(16f);
        var bodyRowH = S(15.5f);
        var summaryRowH = S(15.5f);
        var availForTable = tableBottomLimit - y;
        var neededTableH = headerRowH + sheet.Items.Count * bodyRowH + summaryRowH;
        if (neededTableH > availForTable && availForTable > 0 && sheet.Items.Count > 0)
        {
            var ratio = Math.Max(0.65f, availForTable / neededTableH);
            headerRowH *= ratio;
            bodyRowH *= ratio;
            summaryRowH *= ratio;
        }

        using var gridPaint = new SKPaint { Color = gridColor, Style = SKPaintStyle.Stroke, StrokeWidth = 0.6f, IsAntialias = true };
        using var headerFill = new SKPaint { Color = new SKColor(243, 244, 246), Style = SKPaintStyle.Fill };
        using var summaryFill = new SKPaint { Color = new SKColor(249, 250, 251), Style = SKPaintStyle.Fill };

        var cellPad = MmToPt(1.2f);
        var centerPad = MmToPt(0.4f);

        void DrawRow(string[] cells, float rowH, bool bold, SKTextAlign[] aligns, SKPaint? fill)
        {
            var rowTop = y;
            var rowBottom = rowTop + rowH;
            if (fill is not null)
            {
                canvas.DrawRect(new SKRect(left, rowTop, right, rowBottom), fill);
            }

            for (var i = 0; i < cells.Length; i++)
            {
                canvas.DrawRect(new SKRect(colLeft[i], rowTop, colRight[i], rowBottom), gridPaint);
                var pad = aligns[i] == SKTextAlign.Center ? centerPad : cellPad;
                var cellRect = new SKRect(colLeft[i] + pad, rowTop, colRight[i] - pad, rowBottom);
                DrawBoxText(canvas, cellRect, cells[i], S(8.3f), bold, inkDark, aligns[i]);
            }
            y = rowBottom;
        }

        SKTextAlign[] centerAll = [SKTextAlign.Center, SKTextAlign.Center, SKTextAlign.Center, SKTextAlign.Center, SKTextAlign.Center, SKTextAlign.Center, SKTextAlign.Center, SKTextAlign.Center];
        SKTextAlign[] bodyAlign = [SKTextAlign.Center, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Left, SKTextAlign.Center, SKTextAlign.Right, SKTextAlign.Center, SKTextAlign.Left];

        DrawRow(columns.Select(c => c.Title).ToArray(), headerRowH, bold: true, centerAll, headerFill);

        for (var idx = 0; idx < sheet.Items.Count; idx++)
        {
            var m = sheet.Items[idx];
            DrawRow(
            [
                (sheet.StartIndex + idx).ToString(CultureInfo.InvariantCulture),
                m.Name ?? string.Empty,
                m.Model ?? string.Empty,
                m.Specification ?? string.Empty,
                m.Unit ?? string.Empty,
                m.Quantity.ToString("0.###", CultureInfo.InvariantCulture),
                string.Empty,
                string.Empty
            ], bodyRowH, bold: false, bodyAlign, fill: null);
        }

        var sumTop = y;
        var sumBottom = sumTop + summaryRowH;
        canvas.DrawRect(new SKRect(left, sumTop, right, sumBottom), summaryFill);
        if (sheet.IsLastPage)
        {
            canvas.DrawRect(new SKRect(colLeft[0], sumTop, colRight[4], sumBottom), gridPaint);
            canvas.DrawRect(new SKRect(colLeft[5], sumTop, colRight[5], sumBottom), gridPaint);
            canvas.DrawRect(new SKRect(colLeft[6], sumTop, colRight[7], sumBottom), gridPaint);

            DrawBoxText(canvas, new SKRect(colLeft[0] + cellPad, sumTop, colRight[4] - cellPad, sumBottom), $"合计（共 {plan.TotalItems} 项）", S(8.3f), bold: true, inkDark, SKTextAlign.Right);
            DrawBoxText(canvas, new SKRect(colLeft[5] + cellPad, sumTop, colRight[5] - cellPad, sumBottom), Math.Round(plan.TotalQuantity, 3).ToString("0.###", CultureInfo.InvariantCulture), S(8.3f), bold: true, inkDark, SKTextAlign.Right);
        }
        else
        {
            canvas.DrawRect(new SKRect(left, sumTop, right, sumBottom), gridPaint);
            var contText = $"本页小计 {sheet.Items.Count} 项（接下页 · 第 {sheet.PageNumber}/{sheet.TotalPages} 页）";
            DrawBoxText(canvas, new SKRect(left + cellPad, sumTop, right - cellPad, sumBottom), contText, S(8.3f), bold: true, inkDark, SKTextAlign.Right);
        }
        y = sumBottom;

        var footerY = Math.Max(tableBottomLimit + footerTopPad, y + footerTopPad);
        var noteText = "备注 / 现场改动说明：" + (order.Remark ?? string.Empty).Trim();
        DrawBoxText(canvas, new SKRect(left, footerY, right, footerY + footerNoteH), noteText, S(8.3f), bold: false, inkDark, SKTextAlign.Left);

        var noteLineY = footerY + footerNoteH + S(1f);
        canvas.DrawLine(left, noteLineY, right, noteLineY, gridPaint);

        var signFontPt = S(8.3f);
        var signRowTop = noteLineY + footerGap;
        var signRowBottom = signRowTop + footerSignRowH;

        var colGap = MmToPt((float)signSpec.ColumnGapMm * fontScale);
        var rightColW = Math.Min(MmToPt((float)signSpec.RightColWidthMm * fontScale), totalWidth * 0.56f);
        var rightColLeft = right - rightColW;
        var leftColRight = Math.Max(left + MmToPt(28f * fontScale), rightColLeft - colGap);

        using var signLinePaint = new SKPaint { Color = inkDark, Style = SKPaintStyle.Stroke, StrokeWidth = 0.7f, IsAntialias = true };
        DrawLabeledUnderlineField(canvas, signLinePaint, left, leftColRight, signRowTop, signRowBottom, $"{DeliveryPrintLabels.CustomerSign}：", signFontPt, inkDark);
        DrawReceiptDateField(canvas, signLinePaint, rightColLeft, right, signRowTop, signRowBottom, signFontPt, fontScale, signSpec, inkDark);
    }

    private static void DrawLabeledUnderlineField(
        SKCanvas canvas,
        SKPaint linePaint,
        float xLeft,
        float xRight,
        float rowTop,
        float rowBottom,
        string label,
        float fontSizePt,
        SKColor inkColor)
    {
        if (xRight <= xLeft) return;
        var labelW = MeasureTextWidth(label, fontSizePt, bold: true);
        var labelRight = Math.Min(xRight, xLeft + labelW + 2f);
        DrawBoxText(canvas, new SKRect(xLeft, rowTop, labelRight, rowBottom), label, fontSizePt, bold: true, inkColor, SKTextAlign.Left);
        var lineStart = xLeft + labelW;
        if (xRight - lineStart > 4f)
        {
            var lineY = ComputeBaselineUnderlineY(rowTop, rowBottom, fontSizePt);
            canvas.DrawLine(lineStart, lineY, xRight, lineY, linePaint);
        }
    }

    private static void DrawReceiptDateField(
        SKCanvas canvas,
        SKPaint linePaint,
        float xLeft,
        float xRight,
        float rowTop,
        float rowBottom,
        float fontSizePt,
        float fontScale,
        DeliverySignLayoutSpec signSpec,
        SKColor inkColor)
    {
        if (xRight <= xLeft) return;
        var label = $"{DeliveryPrintLabels.ReceiptDate}：";
        var labelW = MeasureTextWidth(label, fontSizePt, bold: true);
        var yearUnitW = MeasureTextWidth("年", fontSizePt, bold: true);
        var monthUnitW = MeasureTextWidth("月", fontSizePt, bold: true);
        var dayUnitW = MeasureTextWidth("日", fontSizePt, bold: true);
        var unitPad = Math.Max(1f, MmToPt(0.8f * fontScale));

        var yearSlotW = yearUnitW + unitPad * 2f;
        var monthSlotW = monthUnitW + unitPad * 2f;
        var daySlotW = dayUnitW + unitPad;
        var fixedW = labelW + yearSlotW + monthSlotW + daySlotW;
        var availBlanks = Math.Max(MmToPt(18f * fontScale), (xRight - xLeft) - fixedW);
        var blanks = DeliverySignLayout.ComputeDateBlankWidthsPx((int)Math.Round(availBlanks * 10), signSpec);
        var yearBlank = blanks.YearWidthPx / 10f;
        var monthBlank = blanks.MonthWidthPx / 10f;
        var lineY = ComputeBaselineUnderlineY(rowTop, rowBottom, fontSizePt);

        var cx = xLeft;
        DrawBoxText(canvas, new SKRect(cx, rowTop, Math.Min(xRight, cx + labelW + 2f), rowBottom), label, fontSizePt, bold: true, inkColor, SKTextAlign.Left);
        cx += labelW;

        canvas.DrawLine(cx, lineY, Math.Min(xRight, cx + yearBlank), lineY, linePaint);
        cx += yearBlank;

        DrawBoxText(canvas, new SKRect(cx, rowTop, Math.Min(xRight, cx + yearSlotW), rowBottom), "年", fontSizePt, bold: true, inkColor, SKTextAlign.Center);
        cx += yearSlotW;

        canvas.DrawLine(cx, lineY, Math.Min(xRight, cx + monthBlank), lineY, linePaint);
        cx += monthBlank;

        DrawBoxText(canvas, new SKRect(cx, rowTop, Math.Min(xRight, cx + monthSlotW), rowBottom), "月", fontSizePt, bold: true, inkColor, SKTextAlign.Center);
        cx += monthSlotW;

        var dayLineEnd = Math.Max(cx, xRight - daySlotW);
        canvas.DrawLine(cx, lineY, dayLineEnd, lineY, linePaint);
        DrawBoxText(canvas, new SKRect(dayLineEnd, rowTop, xRight, rowBottom), "日", fontSizePt, bold: true, inkColor, SKTextAlign.Right);
    }

    private static float ComputeBaselineUnderlineY(float rowTop, float rowBottom, float fontSizePt)
    {
        var mid = (rowTop + rowBottom) / 2f;
        return Math.Clamp(mid + fontSizePt * 0.42f, rowTop + 1f, rowBottom - 1f);
    }

    private static float MeasureTextWidth(string text, float fontSizePt, bool bold)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        using var font = CreateFont(fontSizePt, bold);
        return font.MeasureText(text);
    }

    private static void DrawBoxText(
        SKCanvas canvas,
        SKRect rect,
        string text,
        float fontSizePt,
        bool bold,
        SKColor color,
        SKTextAlign align)
    {
        if (string.IsNullOrEmpty(text) || rect.Width <= 0.5f || rect.Height <= 0.5f)
        {
            return;
        }

        using var font = CreateFont(fontSizePt, bold);
        using var paint = new SKPaint { Color = color, IsAntialias = true };

        var clipped = TruncateWithEllipsis(text, font, rect.Width);
        font.GetFontMetrics(out var metrics);
        var baselineY = rect.MidY - (metrics.Ascent + metrics.Descent) / 2f;

        var x = align switch
        {
            SKTextAlign.Center => rect.MidX,
            SKTextAlign.Right => rect.Right,
            _ => rect.Left
        };

        canvas.Save();
        canvas.ClipRect(rect);
        canvas.DrawText(clipped, x, baselineY, align, font, paint);
        canvas.Restore();
    }

    private static string TruncateWithEllipsis(string text, SKFont font, float maxWidth)
    {
        if (font.MeasureText(text) <= maxWidth)
        {
            return text;
        }

        const string ellipsis = "…";
        var ellipsisW = font.MeasureText(ellipsis);
        if (ellipsisW >= maxWidth)
        {
            return string.Empty;
        }

        var lo = 0;
        var hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (font.MeasureText(text.AsSpan(0, mid)) + ellipsisW <= maxWidth)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return lo <= 0 ? ellipsis : string.Concat(text.AsSpan(0, lo), ellipsis);
    }

    private static SKFont CreateFont(float sizePt, bool bold)
    {
        var typeface = bold ? CjkTypefaces.Value.Bold : CjkTypefaces.Value.Regular;
        return new SKFont(typeface, sizePt)
        {
            Edging = SKFontEdging.SubpixelAntialias,
            Subpixel = true
        };
    }

    private static (SKTypeface Regular, SKTypeface Bold) LoadCjkTypefaces()
    {
        var fm = SKFontManager.Default;

        foreach (var family in PreferredCjkFamilies)
        {
            var reg = fm.MatchFamily(family, SKFontStyle.Normal);
            if (reg is not null && reg.ContainsGlyph('正') && reg.ContainsGlyph('货'))
            {
                var bold = fm.MatchFamily(family, SKFontStyle.Bold);
                if (bold is null || !bold.ContainsGlyph('正'))
                {
                    bold = reg;
                }
                return (reg, bold);
            }
        }

        var matched = fm.MatchCharacter('正') ?? SKTypeface.Default;
        var matchedBold = fm.MatchFamily(matched.FamilyName, SKFontStyle.Bold) ?? matched;
        return (matched, matchedBold);
    }

    private static float MmToPt(float mm) => mm * PointsPerInch / MmPerInch;
}
