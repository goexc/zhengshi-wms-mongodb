using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using ZhengshiWMS.Core.Export;

namespace ZhengshiWMS.Linux.Infrastructure.Export;

/// <summary>
/// 跨平台 ClosedXML Excel 报表与 UTF-8 BOM CSV 导出引擎（Linux 安全字体回退，避免无 Windows 字体时 AdjustToContents 抛错）。
/// </summary>
public sealed class LinuxExcelReportExporter : IExcelReportExporter
{
    private static readonly string PreferredFontName = OperatingSystem.IsWindows()
        ? "Microsoft YaHei UI"
        : "Noto Sans CJK SC";

    public void ExportWorkbook(string filePath, IReadOnlyList<ExcelTableSheet> sheets)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("导出路径不能为空", nameof(filePath));
        }
        if (sheets is null || sheets.Count == 0)
        {
            throw new ArgumentException("至少需要一个工作表", nameof(sheets));
        }

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var wb = new XLWorkbook();
        var usedSheetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sheetSpec in sheets)
        {
            var safeName = MakeUniqueSheetName(SanitizeSheetName(sheetSpec.SheetName), usedSheetNames);
            var ws = wb.Worksheets.Add(safeName);
            var colCount = Math.Max(1, sheetSpec.Headers.Count);
            var rowCursor = 1;

            if (!string.IsNullOrWhiteSpace(sheetSpec.TitleBanner))
            {
                var titleRange = ws.Range(rowCursor, 1, rowCursor, colCount);
                titleRange.Merge();
                titleRange.FirstCell().Value = sheetSpec.TitleBanner;
                titleRange.Style.Font.Bold = true;
                titleRange.Style.Font.FontSize = 15;
                titleRange.Style.Font.FontName = PreferredFontName;
                titleRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                titleRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                ws.Row(rowCursor).Height = 28;
                rowCursor++;
            }

            if (!string.IsNullOrWhiteSpace(sheetSpec.SubtitleBanner))
            {
                var subRange = ws.Range(rowCursor, 1, rowCursor, colCount);
                subRange.Merge();
                subRange.FirstCell().Value = sheetSpec.SubtitleBanner;
                subRange.Style.Font.FontSize = 10.5;
                subRange.Style.Font.FontName = PreferredFontName;
                subRange.Style.Font.FontColor = XLColor.FromHtml("#374151");
                subRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
                subRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                ws.Row(rowCursor).Height = 20;
                rowCursor++;
            }

            var headerRowIndex = rowCursor;
            for (var c = 0; c < sheetSpec.Headers.Count; c++)
            {
                var cell = ws.Cell(headerRowIndex, c + 1);
                cell.Value = sheetSpec.Headers[c];
                cell.Style.Font.Bold = true;
                cell.Style.Font.FontName = PreferredFontName;
                cell.Style.Font.FontSize = 11;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F6E8A6");
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#9CA3AF");
            }
            ws.Row(headerRowIndex).Height = 24;
            rowCursor++;

            var dataStartRow = rowCursor;
            foreach (var rowValues in sheetSpec.Rows)
            {
                for (var c = 0; c < colCount; c++)
                {
                    var cell = ws.Cell(rowCursor, c + 1);
                    var val = c < rowValues.Count ? rowValues[c] : null;
                    SetCellValue(cell, val);

                    cell.Style.Font.FontName = PreferredFontName;
                    cell.Style.Font.FontSize = 10.5;
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    cell.Style.Alignment.WrapText = true;
                    cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    cell.Style.Border.OutsideBorderColor = XLColor.FromHtml("#D1D5DB");

                    if (sheetSpec.ColumnAlignments is not null
                        && c < sheetSpec.ColumnAlignments.Count
                        && sheetSpec.ColumnAlignments[c].HasValue)
                    {
                        cell.Style.Alignment.Horizontal = MapAlign(sheetSpec.ColumnAlignments[c]!.Value);
                    }

                    if (sheetSpec.ColumnNumberFormats is not null
                        && c < sheetSpec.ColumnNumberFormats.Count
                        && !string.IsNullOrWhiteSpace(sheetSpec.ColumnNumberFormats[c]))
                    {
                        cell.Style.NumberFormat.Format = sheetSpec.ColumnNumberFormats[c]!;
                        if (sheetSpec.ColumnAlignments is null
                            || c >= sheetSpec.ColumnAlignments.Count
                            || !sheetSpec.ColumnAlignments[c].HasValue)
                        {
                            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                        }
                    }
                }
                ws.Row(rowCursor).Height = 22;
                rowCursor++;
            }

            if (sheetSpec.Merges is { Count: > 0 })
            {
                foreach (var merge in sheetSpec.Merges)
                {
                    var r1 = dataStartRow + merge.FirstRow;
                    var r2 = dataStartRow + merge.LastRow;
                    var c1 = merge.FirstColumn + 1;
                    var c2 = merge.LastColumn + 1;
                    if (r1 <= r2 && c1 <= c2)
                    {
                        var range = ws.Range(r1, c1, r2, c2);
                        range.Merge();
                        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    }
                }
            }

            if (sheetSpec.SummaryRow is not null)
            {
                var summary = sheetSpec.SummaryRow;
                for (var c = 0; c < colCount; c++)
                {
                    var cell = ws.Cell(rowCursor, c + 1);
                    var val = c < summary.Values.Count ? summary.Values[c] : null;
                    SetCellValue(cell, val);
                    cell.Style.Font.Bold = true;
                    cell.Style.Font.FontName = PreferredFontName;
                    cell.Style.Font.FontSize = 11;
                    cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F6E8A6");
                    cell.Style.Alignment.Horizontal = summary.ColumnAlignments is not null
                        && summary.ColumnAlignments.TryGetValue(c, out var align)
                        ? MapAlign(align)
                        : XLAlignmentHorizontalValues.Center;
                    cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    cell.Style.Border.TopBorder = XLBorderStyleValues.Medium;
                    cell.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
                    cell.Style.Border.LeftBorder = XLBorderStyleValues.Thin;
                    cell.Style.Border.RightBorder = XLBorderStyleValues.Thin;
                    cell.Style.Border.TopBorderColor = XLColor.FromHtml("#374151");
                    cell.Style.Border.BottomBorderColor = XLColor.FromHtml("#374151");
                    cell.Style.Border.LeftBorderColor = XLColor.FromHtml("#9CA3AF");
                    cell.Style.Border.RightBorderColor = XLColor.FromHtml("#9CA3AF");

                    if (summary.ColumnNumberFormats is not null
                        && summary.ColumnNumberFormats.TryGetValue(c, out var fmt))
                    {
                        cell.Style.NumberFormat.Format = fmt;
                    }
                }

                if (summary.ColumnMerges is { Count: > 0 })
                {
                    foreach (var (c1, c2) in summary.ColumnMerges)
                    {
                        if (c1 <= c2)
                        {
                            ws.Range(rowCursor, c1 + 1, rowCursor, c2 + 1).Merge();
                        }
                    }
                }

                ws.Row(rowCursor).Height = 26;
                rowCursor++;
            }

            if (sheetSpec.FooterLines is { Count: > 0 })
            {
                foreach (var footer in sheetSpec.FooterLines)
                {
                    var footerRange = ws.Range(rowCursor, 1, rowCursor, colCount);
                    footerRange.Merge();
                    footerRange.FirstCell().Value = footer;
                    footerRange.Style.Font.Bold = true;
                    footerRange.Style.Font.FontName = PreferredFontName;
                    footerRange.Style.Font.FontSize = 11;
                    footerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#F0FDF4");
                    footerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    footerRange.Style.Border.OutsideBorderColor = XLColor.FromHtml("#BBF7D0");
                    ws.Row(rowCursor).Height = 23;
                    rowCursor++;
                }
            }

            if (sheetSpec.FreezeHeaderRow)
            {
                ws.SheetView.FreezeRows(headerRowIndex);
            }

            for (var c = 1; c <= colCount; c++)
            {
                var explicitWidth = sheetSpec.ColumnWidths is not null && (c - 1) < sheetSpec.ColumnWidths.Count
                    ? sheetSpec.ColumnWidths[c - 1]
                    : null;
                if (explicitWidth is > 0)
                {
                    ws.Column(c).Width = explicitWidth.Value;
                }
                else
                {
                    ws.Column(c).Width = EstimateColumnWidth(sheetSpec, c - 1);
                }
            }
        }

        wb.SaveAs(filePath);
    }

    public void ExportCsvUtf8Bom(string filePath, IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string?>> rows)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("导出路径不能为空", nameof(filePath));
        }

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(EscapeCsvField)));
        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(",", row.Select(EscapeCsvField)));
        }

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    /// <summary>
    /// 纯字符宽估算列宽（中文按 2 宽、ASCII 按 1 宽），不依赖系统字体度量库，Linux 最小化环境零崩溃。
    /// </summary>
    private static double EstimateColumnWidth(ExcelTableSheet spec, int colIndex)
    {
        double maxUnits = colIndex < spec.Headers.Count ? MeasureDisplayUnits(spec.Headers[colIndex]) + 4 : 10;
        foreach (var row in spec.Rows)
        {
            if (colIndex < row.Count && row[colIndex] is not null)
            {
                var text = Convert.ToString(row[colIndex], CultureInfo.InvariantCulture) ?? string.Empty;
                var units = MeasureDisplayUnits(text) + 3;
                if (units > maxUnits) maxUnits = units;
            }
        }
        return Math.Clamp(maxUnits, 10, 48);
    }

    private static double MeasureDisplayUnits(string text)
    {
        double sum = 0;
        foreach (var ch in text)
        {
            sum += ch > 0x7F ? 2.1 : 1.1;
        }
        return sum;
    }

    private static XLAlignmentHorizontalValues MapAlign(ExcelTextAlign align) => align switch
    {
        ExcelTextAlign.Left => XLAlignmentHorizontalValues.Left,
        ExcelTextAlign.Right => XLAlignmentHorizontalValues.Right,
        _ => XLAlignmentHorizontalValues.Center
    };

    private static void SetCellValue(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                cell.Value = string.Empty;
                break;
            case decimal dec:
                cell.Value = dec;
                break;
            case double dbl:
                cell.Value = dbl;
                break;
            case float flt:
                cell.Value = (double)flt;
                break;
            case long lng:
                cell.Value = lng;
                break;
            case int i:
                cell.Value = i;
                break;
            case bool b:
                cell.Value = b ? "是" : "否";
                break;
            case DateTime dt:
                cell.Value = dt;
                break;
            default:
                cell.Value = value.ToString() ?? string.Empty;
                break;
        }
    }

    private static string EscapeCsvField(string? value)
    {
        var text = value ?? string.Empty;
        text = NeutralizeCsvFormula(text);
        if (text.Contains(',') || text.Contains('"') || text.Contains('\r') || text.Contains('\n'))
        {
            return $"\"{text.Replace("\"", "\"\"")}\"";
        }
        return text;
    }

    private static string NeutralizeCsvFormula(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var trimmedStart = text.TrimStart(' ');
        if (trimmedStart.Length == 0) return text;

        var first = trimmedStart[0];
        if (first is '=' or '+' or '@' or '\t' or '\r')
        {
            return "'" + text;
        }
        if (first == '-' && !decimal.TryParse(trimmedStart, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _))
        {
            return "'" + text;
        }
        return text;
    }

    private static string SanitizeSheetName(string? name)
    {
        var cleaned = string.IsNullOrWhiteSpace(name) ? "报表" : name.Trim();
        foreach (var invalid in new[] { '\\', '/', '*', '?', ':', '[', ']' })
        {
            cleaned = cleaned.Replace(invalid, '_');
        }
        cleaned = cleaned.Trim('\'').Trim();
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = "报表";
        return cleaned.Length > 31 ? cleaned[..31].TrimEnd('\'') : cleaned;
    }

    private static string MakeUniqueSheetName(string baseName, HashSet<string> usedNames)
    {
        if (usedNames.Add(baseName)) return baseName;
        for (var i = 2; i < 1000; i++)
        {
            var suffix = $"_{i}";
            var maxBaseLen = Math.Max(1, 31 - suffix.Length);
            var prefix = baseName.Length > maxBaseLen ? baseName[..maxBaseLen] : baseName;
            var candidate = prefix + suffix;
            if (usedNames.Add(candidate)) return candidate;
        }
        var fallback = $"Sheet_{Guid.NewGuid():N}"[..16];
        usedNames.Add(fallback);
        return fallback;
    }
}
