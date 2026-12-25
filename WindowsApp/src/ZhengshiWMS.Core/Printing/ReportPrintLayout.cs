namespace ZhengshiWMS.Core.Printing;

public enum ReportCellAlign
{
    Left,
    Center,
    Right
}

public sealed record ReportPrintColumn(
    string Header,
    double WidthPercent,
    ReportCellAlign Align = ReportCellAlign.Left,
    bool HeaderBold = true);

public sealed record ReportPrintCell(
    string Text,
    bool Bold = false,
    ReportCellAlign? AlignOverride = null,
    int RowSpan = 1,
    bool IsCoveredBySpan = false);

public sealed record ReportPrintRow(
    IReadOnlyList<ReportPrintCell> Cells,
    bool IsGroupEnd = false);

/// <summary>
/// 通用 A4 横向对账汇总打印文档模型（出库报表 / 入库报表共用）。
/// </summary>
public sealed record ReportPrintDocument(
    string DocumentJobName,
    string CompanyTitle,
    string ReportSubtitle,
    string MetaLeft,
    string MetaCenter,
    string MetaRight,
    IReadOnlyList<ReportPrintColumn> Columns,
    IReadOnlyList<ReportPrintRow> Rows,
    string TotalLabel,
    string TotalWordsText,
    string TotalQuantityText,
    string TotalAmountText,
    string FooterLeft,
    string FooterCenter,
    string FooterRight);

public sealed record ReportPrintPage(
    int PageNumber,
    int TotalPages,
    IReadOnlyList<ReportPrintRow> Rows,
    bool IsLastPage)
{
    public string SummaryTitle => $"第 {PageNumber} / {TotalPages} 页（A4 横向 297×210mm）";
}

public sealed record ReportPrintPlan(
    double PageWidthMm,
    double PageHeightMm,
    int RowsPerPage,
    IReadOnlyList<ReportPrintPage> Pages);

/// <summary>
/// 通用 A4 横向多页报表分页与跨页合并单元格自动拆分布局器。
/// </summary>
public static class ReportPrintPlanner
{
    public const double A4LandscapeWidthMm = 297.0;
    public const double A4LandscapeHeightMm = 210.0;
    public const int DefaultRowsPerPage = 22;

    public static ReportPrintPlan BuildPlan(ReportPrintDocument document, int rowsPerPage = DefaultRowsPerPage)
    {
        var pageSize = Math.Clamp(rowsPerPage, 8, 45);
        var allRows = document.Rows ?? [];
        var colCount = document.Columns.Count;

        if (allRows.Count == 0)
        {
            return new ReportPrintPlan(
                A4LandscapeWidthMm,
                A4LandscapeHeightMm,
                pageSize,
                [new ReportPrintPage(1, 1, [], true)]);
        }

        // 预先将每个被 RowSpan 覆盖的单元格还原其“主格文本与样式”，以便跨页时可以在下一页首行无缝续画
        var masterCells = new ReportPrintCell?[allRows.Count, colCount];
        for (var r = 0; r < allRows.Count; r++)
        {
            var row = allRows[r];
            for (var c = 0; c < colCount && c < row.Cells.Count; c++)
            {
                var cell = row.Cells[c];
                if (!cell.IsCoveredBySpan)
                {
                    var span = Math.Max(1, cell.RowSpan);
                    for (var k = 0; k < span && r + k < allRows.Count; k++)
                    {
                        masterCells[r + k, c] = cell;
                    }
                }
            }
        }

        var totalPages = (allRows.Count + pageSize - 1) / pageSize;
        var pages = new List<ReportPrintPage>(totalPages);

        for (var p = 0; p < totalPages; p++)
        {
            var start = p * pageSize;
            var end = Math.Min(allRows.Count, start + pageSize);
            var sliceCount = end - start;
            var pageRows = new List<ReportPrintRow>(sliceCount);

            for (var localR = 0; localR < sliceCount; localR++)
            {
                var globalR = start + localR;
                var srcRow = allRows[globalR];
                var cells = new List<ReportPrintCell>(colCount);

                for (var c = 0; c < colCount; c++)
                {
                    var srcCell = c < srcRow.Cells.Count ? srcRow.Cells[c] : new ReportPrintCell(string.Empty);

                    // 情况 A：本页第一行且该列处于上一页延续下来的合并区间 -> 重新开启合并单元格
                    if (localR == 0 && srcCell.IsCoveredBySpan)
                    {
                        var master = masterCells[globalR, c] ?? srcCell;
                        var remain = 1;
                        while (localR + remain < sliceCount
                               && c < allRows[globalR + remain].Cells.Count
                               && allRows[globalR + remain].Cells[c].IsCoveredBySpan)
                        {
                            remain++;
                        }
                        cells.Add(master with { RowSpan = remain, IsCoveredBySpan = false });
                        continue;
                    }

                    // 情况 B：未覆盖的主格，裁剪其 RowSpan 不超过本页剩余行数
                    if (!srcCell.IsCoveredBySpan)
                    {
                        var maxSpan = sliceCount - localR;
                        var clippedSpan = Math.Clamp(srcCell.RowSpan, 1, maxSpan);
                        cells.Add(srcCell with { RowSpan = clippedSpan, IsCoveredBySpan = false });
                        continue;
                    }

                    // 情况 C：本页内正常被上方主格覆盖的单元格
                    cells.Add(srcCell with { RowSpan = 1, IsCoveredBySpan = true });
                }

                pageRows.Add(new ReportPrintRow(cells, srcRow.IsGroupEnd || localR == sliceCount - 1));
            }

            pages.Add(new ReportPrintPage(p + 1, totalPages, pageRows, p == totalPages - 1));
        }

        return new ReportPrintPlan(A4LandscapeWidthMm, A4LandscapeHeightMm, pageSize, pages);
    }

    public static MatchedPaperConfig MatchA4LandscapePaper(IReadOnlyList<PrinterPaperForm>? forms)
    {
        var list = forms ?? [];
        foreach (var f in list)
        {
            if (f.Id == DeliveryPaperPresets.WinDmPaperA4
                || (Math.Abs(f.WidthMm - 210) <= 3.5 && Math.Abs(f.HeightMm - 297) <= 3.5))
            {
                var name = string.IsNullOrWhiteSpace(f.Name) ? "A4" : f.Name.Trim();
                return new MatchedPaperConfig(
                    f.Id, name, 0, 0,
                    DeliveryPaperPresets.WinDmOrientLandscape,
                    A4LandscapeWidthMm, A4LandscapeHeightMm,
                    $"已匹配驱动纸型 {name} · 横向（297×210mm）");
            }
        }
        return new MatchedPaperConfig(
            DeliveryPaperPresets.WinDmPaperA4, "A4", 0, 0,
            DeliveryPaperPresets.WinDmOrientLandscape,
            A4LandscapeWidthMm, A4LandscapeHeightMm,
            "默认下发标准 A4 · 横向（297×210mm）");
    }
}
