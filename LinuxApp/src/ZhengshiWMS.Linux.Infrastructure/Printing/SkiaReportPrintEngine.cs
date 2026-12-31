using SkiaSharp;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Linux.Infrastructure.Printing;

/// <summary>
/// 基于 SkiaSharp 的通用 A4 横向（297×210mm）多页对账报表排版、1:1 预览（PNG）与矢量 PDF 引擎（支持跨页 RowSpan 合并单元格续画）。
/// </summary>
public static class SkiaReportPrintEngine
{
    private const float PointsPerInch = 72f;
    private const float MmPerInch = 25.4f;

    public static byte[] RenderPreviewPng(ReportPrintDocument document, ReportPrintPlan plan, int pageIndex, int dpi = 150)
    {
        if (plan.Pages.Count == 0)
        {
            throw new InvalidOperationException("没有可预览的报表页");
        }

        var safeDpi = Math.Clamp(dpi, 72, 400);
        var clamped = Math.Clamp(pageIndex, 0, plan.Pages.Count - 1);
        var page = plan.Pages[clamped];

        var widthPx = Math.Max(1, (int)Math.Round(plan.PageWidthMm * safeDpi / MmPerInch));
        var heightPx = Math.Max(1, (int)Math.Round(plan.PageHeightMm * safeDpi / MmPerInch));

        var info = new SKImageInfo(widthPx, heightPx, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info) ?? throw new InvalidOperationException("无法创建 SkiaSharp 报表离屏画布");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);

        var scale = safeDpi / PointsPerInch;
        var pageW = MmToPt((float)plan.PageWidthMm);
        var pageH = MmToPt((float)plan.PageHeightMm);

        canvas.Save();
        canvas.Scale(scale, scale);
        RenderPage(canvas, pageW, pageH, document, page, drawPaperBorder: true);
        canvas.Restore();

        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 95);
        return data.ToArray();
    }

    public static byte[] RenderPdfBytes(ReportPrintDocument document, ReportPrintPlan plan)
    {
        if (plan.Pages.Count == 0)
        {
            throw new InvalidOperationException("没有可导出的报表页");
        }

        using var ms = new MemoryStream();
        var metadata = new SKDocumentPdfMetadata
        {
            Title = string.IsNullOrWhiteSpace(document.DocumentJobName) ? "正时 WMS 汇总对账报表" : document.DocumentJobName.Trim(),
            Creator = "正时 WMS Linux 客户端",
            Author = document.CompanyTitle
        };

        var pageW = MmToPt((float)plan.PageWidthMm);
        var pageH = MmToPt((float)plan.PageHeightMm);

        using (var pdf = SKDocument.CreatePdf(ms, metadata))
        {
            foreach (var page in plan.Pages)
            {
                using var canvas = pdf.BeginPage(pageW, pageH);
                canvas.Clear(SKColors.White);
                RenderPage(canvas, pageW, pageH, document, page, drawPaperBorder: false);
                pdf.EndPage();
            }
            pdf.Close();
        }

        return ms.ToArray();
    }

    public static void ExportPdf(string filePath, ReportPrintDocument document, ReportPrintPlan plan)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(filePath, RenderPdfBytes(document, plan));
    }

    private static void RenderPage(
        SKCanvas canvas,
        float pageW,
        float pageH,
        ReportPrintDocument doc,
        ReportPrintPage page,
        bool drawPaperBorder)
    {
        var marginX = MmToPt(10f);
        var marginTop = MmToPt(9f);
        var marginBottom = MmToPt(9f);

        var left = marginX;
        var right = pageW - marginX;
        var top = marginTop;
        var bottom = pageH - marginBottom;
        var totalWidth = right - left;
        var y = top;

        var inkDark = new SKColor(17, 24, 39);
        var inkMuted = new SKColor(75, 85, 99);
        var gridColor = new SKColor(55, 65, 81);

        // 1. 抬头与副标题
        if (!string.IsNullOrWhiteSpace(doc.CompanyTitle))
        {
            var titleH = 18f;
            DrawBoxText(canvas, new SKRect(left, y, right, y + titleH), doc.CompanyTitle.Trim(), 14f, bold: true, inkDark, SKTextAlign.Center);
            y += titleH + 2f;
        }
        if (!string.IsNullOrWhiteSpace(doc.ReportSubtitle))
        {
            var subH = 13f;
            DrawBoxText(canvas, new SKRect(left, y, right, y + subH), doc.ReportSubtitle.Trim(), 10f, bold: true, inkDark, SKTextAlign.Center);
            y += subH + 4f;
        }

        // 2. 三列元数据行
        var metaH = 12f;
        var third = totalWidth / 3f;
        DrawBoxText(canvas, new SKRect(left, y, left + third, y + metaH), doc.MetaLeft ?? string.Empty, 8.2f, bold: false, inkMuted, SKTextAlign.Left);
        DrawBoxText(canvas, new SKRect(left + third, y, left + third * 2f, y + metaH), doc.MetaCenter ?? string.Empty, 8.2f, bold: false, inkMuted, SKTextAlign.Center);
        DrawBoxText(canvas, new SKRect(left + third * 2f, y, right, y + metaH), doc.MetaRight ?? string.Empty, 8.2f, bold: false, inkMuted, SKTextAlign.Right);
        y += metaH + 5f;

        // 3. 底部预留区（合计行 + 页脚）
        var footerH = 14f;
        var totalRowH = page.IsLastPage ? 20f : 0f;
        var tableBottomLimit = bottom - footerH - 4f - totalRowH;

        var cols = doc.Columns;
        var colCount = cols.Count;
        var colLeft = new float[colCount];
        var colRight = new float[colCount];
        var weightSum = cols.Sum(c => Math.Max(1.0, c.WidthPercent));
        var curX = left;
        for (var i = 0; i < colCount; i++)
        {
            colLeft[i] = curX;
            if (i == colCount - 1)
            {
                colRight[i] = right;
            }
            else
            {
                curX += (float)(totalWidth * Math.Max(1.0, cols[i].WidthPercent) / weightSum);
                colRight[i] = curX;
            }
        }

        var headerRowH = 19f;
        var rowCount = Math.Max(1, page.Rows.Count);
        var availBodyH = Math.Max(40f, tableBottomLimit - y - headerRowH);
        var bodyRowH = Math.Clamp(availBodyH / rowCount, 12.5f, 18.5f);

        using var gridPaint = new SKPaint { Color = gridColor, Style = SKPaintStyle.Stroke, StrokeWidth = 0.55f, IsAntialias = true };
        using var groupEndPaint = new SKPaint { Color = inkDark, Style = SKPaintStyle.Stroke, StrokeWidth = 0.9f, IsAntialias = true };
        using var headerFill = new SKPaint { Color = new SKColor(246, 232, 166), Style = SKPaintStyle.Fill };
        using var zebraFill = new SKPaint { Color = new SKColor(249, 250, 251), Style = SKPaintStyle.Fill };
        using var totalFill = new SKPaint { Color = new SKColor(254, 249, 195), Style = SKPaintStyle.Fill };

        // 表头
        var headerTop = y;
        var headerBottom = headerTop + headerRowH;
        canvas.DrawRect(new SKRect(left, headerTop, right, headerBottom), headerFill);
        for (var c = 0; c < colCount; c++)
        {
            var r = new SKRect(colLeft[c], headerTop, colRight[c], headerBottom);
            canvas.DrawRect(r, gridPaint);
            DrawBoxText(canvas, InflateInner(r, 2f), cols[c].Header, 8.2f, cols[c].HeaderBold, inkDark, SKTextAlign.Center);
        }
        y = headerBottom;

        // 明细行（双 Pass 渲染：先填单元格背景，再绘边框/文字/组底粗线，彻底杜绝 RowSpan 合并格被后续行覆盖）
        var bodyTop = y;
        using var whiteFill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };

        // Pass 1: 单元格背景
        for (var rIdx = 0; rIdx < page.Rows.Count; rIdx++)
        {
            var row = page.Rows[rIdx];
            var rowTop = bodyTop + rIdx * bodyRowH;
            for (var c = 0; c < colCount; c++)
            {
                var cell = c < row.Cells.Count ? row.Cells[c] : new ReportPrintCell(string.Empty);
                if (cell.IsCoveredBySpan) continue;
                var span = Math.Clamp(cell.RowSpan, 1, page.Rows.Count - rIdx);
                var cellRect = new SKRect(colLeft[c], rowTop, colRight[c], rowTop + span * bodyRowH);
                var fill = (span == 1 && rIdx % 2 == 1) ? zebraFill : whiteFill;
                canvas.DrawRect(cellRect, fill);
            }
        }

        // Pass 2: 单元格网格线与文本
        for (var rIdx = 0; rIdx < page.Rows.Count; rIdx++)
        {
            var row = page.Rows[rIdx];
            var rowTop = bodyTop + rIdx * bodyRowH;
            for (var c = 0; c < colCount; c++)
            {
                var cell = c < row.Cells.Count ? row.Cells[c] : new ReportPrintCell(string.Empty);
                if (cell.IsCoveredBySpan) continue;
                var span = Math.Clamp(cell.RowSpan, 1, page.Rows.Count - rIdx);
                var cellRect = new SKRect(colLeft[c], rowTop, colRight[c], rowTop + span * bodyRowH);

                canvas.DrawRect(cellRect, gridPaint);
                var align = MapAlign(cell.AlignOverride ?? cols[c].Align);
                DrawBoxText(canvas, InflateInner(cellRect, 2f), cell.Text ?? string.Empty, 7.8f, cell.Bold, inkDark, align, autoShrinkMinPt: 6.0f);
            }
        }

        // Pass 3: 组末强调底线
        for (var rIdx = 0; rIdx < page.Rows.Count; rIdx++)
        {
            if (page.Rows[rIdx].IsGroupEnd)
            {
                var rowBottom = bodyTop + (rIdx + 1) * bodyRowH;
                canvas.DrawLine(left, rowBottom, right, rowBottom, groupEndPaint);
            }
        }
        y = bodyTop + page.Rows.Count * bodyRowH;

        // 末页总计行
        if (page.IsLastPage)
        {
            var tTop = y;
            var tBottom = tTop + totalRowH;
            canvas.DrawRect(new SKRect(left, tTop, right, tBottom), totalFill);
            canvas.DrawRect(new SKRect(left, tTop, right, tBottom), groupEndPaint);

            var labelText = string.IsNullOrWhiteSpace(doc.TotalWordsText)
                ? doc.TotalLabel
                : $"{doc.TotalLabel}   {doc.TotalWordsText}";
            var rightBlock = string.IsNullOrWhiteSpace(doc.TotalAmountText)
                ? $"总数量：{doc.TotalQuantityText}"
                : $"总数量：{doc.TotalQuantityText}    合计金额：{doc.TotalAmountText}";

            var splitX = left + totalWidth * 0.58f;
            DrawBoxText(canvas, new SKRect(left + 5f, tTop, splitX - 4f, tBottom), labelText ?? string.Empty, 8.5f, bold: true, inkDark, SKTextAlign.Left);
            DrawBoxText(canvas, new SKRect(splitX, tTop, right - 5f, tBottom), rightBlock, 8.8f, bold: true, new SKColor(185, 28, 28), SKTextAlign.Right);
        }

        // 页脚
        var footerTop = bottom - footerH;
        DrawBoxText(canvas, new SKRect(left, footerTop, left + third, bottom), doc.FooterLeft ?? string.Empty, 7.8f, bold: false, inkMuted, SKTextAlign.Left);
        DrawBoxText(canvas, new SKRect(left + third, footerTop, left + third * 2f, bottom), doc.FooterCenter ?? string.Empty, 7.8f, bold: false, inkMuted, SKTextAlign.Center);
        var rightFooter = string.IsNullOrWhiteSpace(doc.FooterRight)
            ? $"第 {page.PageNumber} / {page.TotalPages} 页"
            : $"{doc.FooterRight}  ·  第 {page.PageNumber}/{page.TotalPages} 页";
        DrawBoxText(canvas, new SKRect(left + third * 2f, footerTop, right, bottom), rightFooter, 7.8f, bold: false, inkMuted, SKTextAlign.Right);

        if (drawPaperBorder)
        {
            using var borderPaint = new SKPaint { Color = new SKColor(180, 186, 196), Style = SKPaintStyle.Stroke, StrokeWidth = 0.75f };
            canvas.DrawRect(new SKRect(0.5f, 0.5f, pageW - 0.5f, pageH - 0.5f), borderPaint);
        }
    }

    private static SKRect InflateInner(SKRect rect, float padX)
        => new(rect.Left + padX, rect.Top + 0.5f, rect.Right - padX, rect.Bottom - 0.5f);

    private static SKTextAlign MapAlign(ReportCellAlign align) => align switch
    {
        ReportCellAlign.Center => SKTextAlign.Center,
        ReportCellAlign.Right => SKTextAlign.Right,
        _ => SKTextAlign.Left
    };

    private static void DrawBoxText(SKCanvas canvas, SKRect rect, string text, float sizePt, bool bold, SKColor color, SKTextAlign align, float? autoShrinkMinPt = null)
    {
        if (string.IsNullOrEmpty(text) || rect.Width <= 1f || rect.Height <= 1f) return;
        var (reg, bld) = SkiaDeliveryPrintEngine.GetCjkTypefaces();
        var actualSize = sizePt;
        using var font = new SKFont(bold ? bld : reg, actualSize) { Edging = SKFontEdging.SubpixelAntialias, Subpixel = true };
        if (autoShrinkMinPt.HasValue && font.MeasureText(text) > rect.Width)
        {
            var measured = font.MeasureText(text);
            if (measured > 0f)
            {
                var scaled = actualSize * (rect.Width / measured) * 0.97f;
                font.Size = Math.Clamp(scaled, autoShrinkMinPt.Value, actualSize);
            }
        }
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
        if (font.MeasureText(text) <= maxWidth) return text;
        const string ellipsis = "…";
        var ew = font.MeasureText(ellipsis);
        if (ew >= maxWidth) return string.Empty;
        var lo = 0;
        var hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (font.MeasureText(text.AsSpan(0, mid)) + ew <= maxWidth) lo = mid;
            else hi = mid - 1;
        }
        return lo <= 0 ? ellipsis : string.Concat(text.AsSpan(0, lo), ellipsis);
    }

    private static float MmToPt(float mm) => mm * PointsPerInch / MmPerInch;

    public static ReportPrintDocument CreateSampleDocument(bool canViewPrice = true, int rowCount = 34)
    {
        var baseDep = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        var baseRec = new DateTimeOffset(2026, 12, 2, 15, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        var materials = new (string Id, string Model, string Name, string Spec, string Unit, decimal Price)[]
        {
            ("mat-01", "GB/T70.1-M8x25", "内六角圆柱头螺钉", "M8×25 12.9级 发黑", "千件", 128.500m),
            ("mat-02", "GB/T97.1-M8", "304不锈钢平垫圈", "Φ8.4×16×1.6", "千件", 36.200m),
            ("mat-03", "GB/T6170-M10", "六角螺母 8级镀锌", "M10 蓝白锌", "千件", 82.000m),
            ("mat-04", "DIN912-M6x20", "不锈钢内六角螺钉", "M6×20 A2-70", "千件", 95.400m),
            ("mat-05", "GB/T93-M10", "弹簧垫圈 65Mn", "Φ10 达克罗", "千件", 44.800m),
            ("mat-06", "ISO7380-M5x12", "盘头内六角螺钉", "M5×12 10.9级", "千件", 61.300m),
            ("mat-07", "GB/T5783-M12x40", "全牙外六角螺栓", "M12×40 8.8级 热镀锌", "千件", 248.000m),
            ("mat-08", "DIN985-M8", "尼龙锁紧螺母", "M8 304不锈钢", "千件", 112.600m),
            ("mat-09", "CUSTOM-PIN-01", "非标精密定位销", "Φ6×30 H7 淬火HRC58", "件", 3.850m)
        };

        var records = new List<OutboundOrderRecord>(rowCount);
        for (var i = 0; i < rowCount; i++)
        {
            var m = materials[i / 4 % materials.Length];
            var orderSeq = (i % 7) + 1;
            records.Add(new OutboundOrderRecord
            {
                Id = $"rec-{i + 1}",
                Code = $"CK202612{orderSeq:00}00{(i % 3) + 1}",
                OrderCode = $"CK202612{orderSeq:00}00{(i % 3) + 1}",
                OperatingEntityName = "昆山正时精密五金有限公司",
                OperatingEntityShortName = "正时五金",
                DepartureDate = baseDep + (orderSeq * 86400L),
                ReceiptDate = baseRec + (orderSeq * 86400L),
                MaterialId = m.Id,
                Index = i + 1,
                Model = m.Model,
                Name = m.Name,
                Specification = m.Spec,
                Unit = m.Unit,
                Price = m.Price,
                Quantity = 10m + ((i % 5) + 1) * 5m
            });
        }

        var snapshot = OutboundReportBuilder.Analyze(records);
        return OutboundReportBuilder.BuildPrintDocument(
            snapshot,
            OutboundReportViewMode.ByMaterial,
            companyTitle: "昆山正时精密五金有限公司",
            customerName: "苏州精工装备制造有限公司",
            startDate: "2026-12-01",
            endDate: "2026-12-31",
            canViewPrice: canViewPrice);
    }
}
