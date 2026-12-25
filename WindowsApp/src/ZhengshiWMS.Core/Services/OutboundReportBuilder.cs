using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Printing;

namespace ZhengshiWMS.Core.Services;

public enum OutboundReportViewMode
{
    ByMaterial,
    ByOrder
}

public sealed record OutboundReportRowModel(
    int GroupIndex,
    bool IsGroupFirst,
    bool IsGroupEnd,
    int GroupRowSpan,
    string OrderCode,
    string DepartureDateText,
    string ReceiptDateText,
    string Model,
    string Name,
    string Specification,
    string Unit,
    decimal Price,
    decimal Quantity,
    decimal LineAmount,
    decimal GroupTotalQuantity,
    decimal GroupTotalAmount,
    bool CanViewPrice = true)
{
    public bool IsUnpriced => CanViewPrice && Price <= 0m;
    public string GroupIndexText => IsGroupFirst ? GroupIndex.ToString() : string.Empty;
    public string PriceText => CanViewPrice ? OutboundDomainHelper.FormatPrecisionMoney(Price) : "-";
    public string QuantityText => OutboundDomainHelper.FormatQty(Quantity);
    public string LineAmountText => CanViewPrice ? OutboundDomainHelper.FormatPrecisionMoney(LineAmount) : "-";
    public string GroupTotalQuantityText => IsGroupFirst ? OutboundDomainHelper.FormatQty(GroupTotalQuantity) : string.Empty;
    public string GroupTotalAmountText => IsGroupFirst ? (CanViewPrice ? $"¥{OutboundDomainHelper.FormatPrecisionMoney(GroupTotalAmount)}" : "-") : string.Empty;
}

public sealed record OutboundReportSnapshot(
    IReadOnlyList<OutboundOrderRecord> Records,
    IReadOnlyList<IReadOnlyList<OutboundOrderRecord>> MaterialGroups,
    IReadOnlyList<IReadOnlyList<OutboundOrderRecord>> OrderGroups,
    int OrderCount,
    int MaterialKindCount,
    int UnpricedLineCount,
    decimal TotalQuantity,
    decimal TotalAmount,
    string UnitSummaryText,
    string ChineseUpperAmount);

/// <summary>
/// 出库报表聚合、1:1 Excel 导出模型与 A4 横向打印文档构建器（完全对齐 web/src/views/outbound/report/index.vue）。
/// </summary>
public static class OutboundReportBuilder
{
    public static OutboundReportSnapshot Analyze(IReadOnlyList<OutboundOrderRecord>? records)
    {
        var list = records ?? [];
        var materialGroups = list
            .GroupBy(r => r.MaterialId ?? string.Empty, StringComparer.Ordinal)
            .Select(g => (IReadOnlyList<OutboundOrderRecord>)g.OrderBy(r => r, RecordComparer.Instance).ToList())
            .OrderBy(g => g[0].Model ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(g => g[0].Name ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(g => g[0].Specification ?? string.Empty, StringComparer.Ordinal)
            .ToList();

        var sortedAll = list.OrderBy(r => r, RecordComparer.Instance).ToList();
        var orderGroups = sortedAll
            .GroupBy(r => r.EffectiveOrderCode, StringComparer.Ordinal)
            .Select(g => (IReadOnlyList<OutboundOrderRecord>)g.OrderBy(r => r, RecordComparer.Instance).ToList())
            .ToList();

        decimal totalQty = 0m;
        decimal totalAmt = 0m;
        var unpriced = 0;
        var unitMap = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var unitOrder = new List<string>();

        foreach (var r in list)
        {
            totalQty += r.Quantity;
            totalAmt += r.Quantity * r.Price;
            if (r.Price <= 0m) unpriced++;

            var unit = string.IsNullOrWhiteSpace(r.Unit) ? "件" : r.Unit.Trim();
            if (!unitMap.ContainsKey(unit))
            {
                unitMap[unit] = 0m;
                unitOrder.Add(unit);
            }
            unitMap[unit] += r.Quantity;
        }

        string unitSummary;
        if (unitOrder.Count == 0)
        {
            unitSummary = "0 件";
        }
        else if (unitOrder.Count == 1)
        {
            unitSummary = $"{OutboundDomainHelper.FormatQty(totalQty)} {unitOrder[0]}";
        }
        else
        {
            unitSummary = string.Join(" / ", unitOrder.Select(u => $"{OutboundDomainHelper.FormatQty(unitMap[u])} {u}"));
        }

        return new OutboundReportSnapshot(
            list,
            materialGroups,
            orderGroups,
            orderGroups.Count,
            materialGroups.Count,
            unpriced,
            totalQty,
            totalAmt,
            unitSummary,
            MoneyPrecision.ToChineseUpper(totalAmt));
    }

    public static string ResolveCompanyTitle(
        string? filterEntityName,
        IReadOnlyList<OutboundOrderRecord>? records,
        string? customerEntityName,
        string? accountCompanyName)
    {
        if (!string.IsNullOrWhiteSpace(filterEntityName))
        {
            return filterEntityName.Trim();
        }
        if (records is { Count: > 0 })
        {
            var distinct = records
                .Select(r => (r.OperatingEntityName ?? string.Empty).Trim())
                .Where(x => !string.IsNullOrEmpty(x))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (distinct.Count == 1)
            {
                return distinct[0];
            }
        }
        if (!string.IsNullOrWhiteSpace(customerEntityName))
        {
            return customerEntityName.Trim();
        }
        return !string.IsNullOrWhiteSpace(accountCompanyName)
            ? accountCompanyName.Trim()
            : "诸城市双喜机械有限公司";
    }

    public static List<OutboundReportRowModel> BuildDisplayRows(
        OutboundReportSnapshot snapshot,
        OutboundReportViewMode mode,
        bool canViewPrice = true)
    {
        var groups = mode == OutboundReportViewMode.ByMaterial ? snapshot.MaterialGroups : snapshot.OrderGroups;
        var rows = new List<OutboundReportRowModel>(snapshot.Records.Count);

        for (var gIdx = 0; gIdx < groups.Count; gIdx++)
        {
            var group = groups[gIdx];
            var gQty = group.Sum(r => r.Quantity);
            var gAmt = canViewPrice ? group.Sum(r => r.Quantity * r.Price) : 0m;
            for (var rIdx = 0; rIdx < group.Count; rIdx++)
            {
                var r = group[rIdx];
                rows.Add(new OutboundReportRowModel(
                    GroupIndex: gIdx + 1,
                    IsGroupFirst: rIdx == 0,
                    IsGroupEnd: rIdx == group.Count - 1,
                    GroupRowSpan: group.Count,
                    OrderCode: r.EffectiveOrderCode,
                    DepartureDateText: BeijingTime.FormatDate(r.DepartureDate),
                    ReceiptDateText: BeijingTime.FormatDate(r.ReceiptDate),
                    Model: r.Model,
                    Name: r.Name,
                    Specification: r.Specification,
                    Unit: r.Unit,
                    Price: canViewPrice ? r.Price : 0m,
                    Quantity: r.Quantity,
                    LineAmount: canViewPrice ? r.Quantity * r.Price : 0m,
                    GroupTotalQuantity: gQty,
                    GroupTotalAmount: gAmt,
                    CanViewPrice: canViewPrice));
            }
        }

        return rows;
    }

    public static string BuildDefaultExcelFileName(string? customerName, OutboundReportViewMode mode, string startDate, string endDate)
    {
        var modeLabel = mode == OutboundReportViewMode.ByMaterial ? "按物料" : "按单据";
        var custPart = string.IsNullOrWhiteSpace(customerName) ? string.Empty : $"{SanitizeFileNamePart(customerName.Trim())}-";
        return $"出库报表-{custPart}{modeLabel}-{startDate}-{endDate}.xlsx";
    }

    /// <summary>
    /// 1:1 复刻 Web 端 exportByOrder / exportByMaterial 的列样式、分组纵合并及底部黄底总计行；
    /// 无价格权限时自动裁剪单价、金额、总金额及大写金额列，严防财务敏感数据泄露。
    /// </summary>
    public static ExcelTableSheet BuildExcelSheet(
        OutboundReportSnapshot snapshot,
        OutboundReportViewMode mode,
        string companyTitle,
        string customerName,
        string startDate,
        string endDate,
        bool canViewPrice = true)
    {
        var isMaterial = mode == OutboundReportViewMode.ByMaterial;
        var groups = isMaterial ? snapshot.MaterialGroups : snapshot.OrderGroups;
        var sheetName = isMaterial ? "按物料导出" : "按单据导出";

        string[] headers = canViewPrice
            ? ["序号", "产品型号", "名称", "规格", "签收日期", "出库单编号", "单价", "数量", "总数量", "金额", "总金额"]
            : ["序号", "产品型号", "名称", "规格", "签收日期", "出库单编号", "数量", "总数量"];
        double?[] widths = canViewPrice
            ? [8, 24, 18, 24, 14, 22, 12, 12, 12, 14, 14]
            : [8, 24, 18, 24, 14, 22, 12, 12];
        string?[] formats = canViewPrice
            ? [null, null, null, null, null, null, "#,##0.000", "#,##0.###", "#,##0.###", "#,##0.000", "#,##0.000"]
            : [null, null, null, null, null, null, "#,##0.###", "#,##0.###"];
        ExcelTextAlign?[] aligns = canViewPrice
            ? [
                ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center,
                ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Right, ExcelTextAlign.Right,
                ExcelTextAlign.Right, ExcelTextAlign.Right, ExcelTextAlign.Right
            ]
            : [
                ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center,
                ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Right, ExcelTextAlign.Right
            ];

        var rows = new List<IReadOnlyList<object?>>(snapshot.Records.Count);
        var merges = new List<ExcelCellMerge>();
        int[] mergeCols = canViewPrice
            ? (isMaterial ? [0, 1, 2, 3, 8, 10] : [0, 4, 5, 8, 10])
            : (isMaterial ? [0, 1, 2, 3, 7] : [0, 4, 5, 7]);

        var rowCursor = 0;
        for (var gIdx = 0; gIdx < groups.Count; gIdx++)
        {
            var group = groups[gIdx];
            var startRow = rowCursor;
            var gQty = group.Sum(r => r.Quantity);
            var gAmt = canViewPrice ? group.Sum(r => r.Quantity * r.Price) : 0m;

            foreach (var r in group)
            {
                if (canViewPrice)
                {
                    rows.Add(
                    [
                        gIdx + 1,
                        r.Model,
                        r.Name,
                        r.Specification,
                        BeijingTime.FormatDate(r.ReceiptDate),
                        r.EffectiveOrderCode,
                        r.Price,
                        r.Quantity,
                        gQty,
                        r.Quantity * r.Price,
                        gAmt
                    ]);
                }
                else
                {
                    rows.Add(
                    [
                        gIdx + 1,
                        r.Model,
                        r.Name,
                        r.Specification,
                        BeijingTime.FormatDate(r.ReceiptDate),
                        r.EffectiveOrderCode,
                        r.Quantity,
                        gQty
                    ]);
                }
                rowCursor++;
            }

            var endRow = rowCursor - 1;
            if (endRow > startRow)
            {
                foreach (var col in mergeCols)
                {
                    merges.Add(new ExcelCellMerge(startRow, col, endRow, col));
                }
            }
        }

        var summaryRow = canViewPrice
            ? new ExcelSummaryRow(
                Values: ["总计", $"共 {snapshot.OrderCount} 单 · {snapshot.MaterialKindCount} 种物料 · 大写：人民币{snapshot.ChineseUpperAmount}", null, null, null, null, null, null, snapshot.TotalQuantity, null, snapshot.TotalAmount],
                ColumnMerges: [(1, 7)],
                ColumnNumberFormats: new Dictionary<int, string>
                {
                    [8] = "#,##0.###",
                    [10] = "#,##0.000"
                },
                ColumnAlignments: new Dictionary<int, ExcelTextAlign>
                {
                    [0] = ExcelTextAlign.Center,
                    [1] = ExcelTextAlign.Left,
                    [8] = ExcelTextAlign.Right,
                    [10] = ExcelTextAlign.Right
                })
            : new ExcelSummaryRow(
                Values: ["总计", $"共 {snapshot.OrderCount} 单 · {snapshot.MaterialKindCount} 种物料 · 总数量：{snapshot.UnitSummaryText}", null, null, null, null, null, snapshot.TotalQuantity],
                ColumnMerges: [(1, 6)],
                ColumnNumberFormats: new Dictionary<int, string>
                {
                    [7] = "#,##0.###"
                },
                ColumnAlignments: new Dictionary<int, ExcelTextAlign>
                {
                    [0] = ExcelTextAlign.Center,
                    [1] = ExcelTextAlign.Left,
                    [7] = ExcelTextAlign.Right
                });

        return new ExcelTableSheet(
            SheetName: sheetName,
            TitleBanner: $"{companyTitle}（{startDate} 至 {endDate}）",
            SubtitleBanner: $"客户：{(string.IsNullOrWhiteSpace(customerName) ? "全部客户" : customerName)}",
            Headers: headers,
            Rows: rows,
            ColumnNumberFormats: formats,
            Merges: merges,
            FooterLines: null,
            FreezeHeaderRow: true,
            ColumnWidths: widths,
            ColumnAlignments: aligns,
            SummaryRow: summaryRow);
    }

    /// <summary>
    /// 1:1 复刻 Web 端 A4 横向打印对账汇总表（含价格 12 列 / 无价格 9 列 + 合并组列 + 汇总行 + 底部签字栏）。
    /// </summary>
    public static ReportPrintDocument BuildPrintDocument(
        OutboundReportSnapshot snapshot,
        OutboundReportViewMode mode,
        string companyTitle,
        string customerName,
        string startDate,
        string endDate,
        bool canViewPrice = true)
    {
        var isMaterial = mode == OutboundReportViewMode.ByMaterial;
        var groups = isMaterial ? snapshot.MaterialGroups : snapshot.OrderGroups;

        ReportPrintColumn[] columns = canViewPrice
            ? (isMaterial
                ? [
                    new("序", 4.0, ReportCellAlign.Center),
                    new("产品型号", 13.0, ReportCellAlign.Left),
                    new("物料名称", 11.0, ReportCellAlign.Left),
                    new("规格", 12.0, ReportCellAlign.Left),
                    new("出库日期", 8.0, ReportCellAlign.Center),
                    new("签收日期", 8.0, ReportCellAlign.Center),
                    new("出库单号", 12.0, ReportCellAlign.Center),
                    new("单价", 7.0, ReportCellAlign.Right),
                    new("数量", 6.0, ReportCellAlign.Right),
                    new("小计数量", 6.0, ReportCellAlign.Right),
                    new("金额", 6.5, ReportCellAlign.Right),
                    new("小计金额", 6.5, ReportCellAlign.Right)
                ]
                : [
                    new("序", 4.0, ReportCellAlign.Center),
                    new("出库单号", 12.0, ReportCellAlign.Center),
                    new("出库日期", 8.0, ReportCellAlign.Center),
                    new("签收日期", 8.0, ReportCellAlign.Center),
                    new("产品型号", 13.0, ReportCellAlign.Left),
                    new("物料名称", 11.0, ReportCellAlign.Left),
                    new("规格", 12.0, ReportCellAlign.Left),
                    new("单价", 7.0, ReportCellAlign.Right),
                    new("数量", 6.0, ReportCellAlign.Right),
                    new("本单数量", 6.0, ReportCellAlign.Right),
                    new("金额", 6.5, ReportCellAlign.Right),
                    new("本单金额", 6.5, ReportCellAlign.Right)
                ])
            : (isMaterial
                ? [
                    new("序", 5.0, ReportCellAlign.Center),
                    new("产品型号", 17.0, ReportCellAlign.Left),
                    new("物料名称", 15.0, ReportCellAlign.Left),
                    new("规格", 16.0, ReportCellAlign.Left),
                    new("出库日期", 9.0, ReportCellAlign.Center),
                    new("签收日期", 9.0, ReportCellAlign.Center),
                    new("出库单号", 14.0, ReportCellAlign.Center),
                    new("数量", 7.5, ReportCellAlign.Right),
                    new("小计数量", 7.5, ReportCellAlign.Right)
                ]
                : [
                    new("序", 5.0, ReportCellAlign.Center),
                    new("出库单号", 14.0, ReportCellAlign.Center),
                    new("出库日期", 9.0, ReportCellAlign.Center),
                    new("签收日期", 9.0, ReportCellAlign.Center),
                    new("产品型号", 17.0, ReportCellAlign.Left),
                    new("物料名称", 15.0, ReportCellAlign.Left),
                    new("规格", 16.0, ReportCellAlign.Left),
                    new("数量", 7.5, ReportCellAlign.Right),
                    new("本单数量", 7.5, ReportCellAlign.Right)
                ]);

        var printRows = new List<ReportPrintRow>(snapshot.Records.Count);
        for (var gIdx = 0; gIdx < groups.Count; gIdx++)
        {
            var group = groups[gIdx];
            var len = group.Count;
            var gQty = group.Sum(r => r.Quantity);
            var gAmt = canViewPrice ? group.Sum(r => r.Quantity * r.Price) : 0m;
            var gQtyText = OutboundDomainHelper.FormatQty(gQty);
            var gAmtText = $"¥{OutboundDomainHelper.FormatPrecisionMoney(gAmt)}";

            for (var rIdx = 0; rIdx < len; rIdx++)
            {
                var r = group[rIdx];
                var first = rIdx == 0;
                var last = rIdx == len - 1;
                var lineAmt = canViewPrice ? r.Quantity * r.Price : 0m;

                ReportPrintCell SpanCell(string text, bool bold = false)
                    => first
                        ? new ReportPrintCell(text, Bold: bold, RowSpan: len, IsCoveredBySpan: false)
                        : new ReportPrintCell(string.Empty, Bold: bold, RowSpan: 1, IsCoveredBySpan: true);

                List<ReportPrintCell> cells = canViewPrice
                    ? (isMaterial
                        ? [
                            SpanCell((gIdx + 1).ToString()),
                            SpanCell(r.Model, bold: true),
                            SpanCell(r.Name),
                            SpanCell(r.Specification),
                            new(BeijingTime.FormatDate(r.DepartureDate)),
                            new(BeijingTime.FormatDate(r.ReceiptDate)),
                            new(r.EffectiveOrderCode),
                            new(OutboundDomainHelper.FormatPrecisionMoney(r.Price)),
                            new(OutboundDomainHelper.FormatQty(r.Quantity)),
                            SpanCell(gQtyText, bold: true),
                            new(OutboundDomainHelper.FormatPrecisionMoney(lineAmt)),
                            SpanCell(gAmtText, bold: true)
                        ]
                        : [
                            SpanCell((gIdx + 1).ToString()),
                            SpanCell(r.EffectiveOrderCode, bold: true),
                            SpanCell(BeijingTime.FormatDate(r.DepartureDate)),
                            SpanCell(BeijingTime.FormatDate(r.ReceiptDate)),
                            new(r.Model, Bold: true),
                            new(r.Name),
                            new(r.Specification),
                            new(OutboundDomainHelper.FormatPrecisionMoney(r.Price)),
                            new(OutboundDomainHelper.FormatQty(r.Quantity)),
                            SpanCell(gQtyText, bold: true),
                            new(OutboundDomainHelper.FormatPrecisionMoney(lineAmt)),
                            SpanCell(gAmtText, bold: true)
                        ])
                    : (isMaterial
                        ? [
                            SpanCell((gIdx + 1).ToString()),
                            SpanCell(r.Model, bold: true),
                            SpanCell(r.Name),
                            SpanCell(r.Specification),
                            new(BeijingTime.FormatDate(r.DepartureDate)),
                            new(BeijingTime.FormatDate(r.ReceiptDate)),
                            new(r.EffectiveOrderCode),
                            new(OutboundDomainHelper.FormatQty(r.Quantity)),
                            SpanCell(gQtyText, bold: true)
                        ]
                        : [
                            SpanCell((gIdx + 1).ToString()),
                            SpanCell(r.EffectiveOrderCode, bold: true),
                            SpanCell(BeijingTime.FormatDate(r.DepartureDate)),
                            SpanCell(BeijingTime.FormatDate(r.ReceiptDate)),
                            new(r.Model, Bold: true),
                            new(r.Name),
                            new(r.Specification),
                            new(OutboundDomainHelper.FormatQty(r.Quantity)),
                            SpanCell(gQtyText, bold: true)
                        ]);

                printRows.Add(new ReportPrintRow(cells, IsGroupEnd: last));
            }
        }

        var safeCustomer = string.IsNullOrWhiteSpace(customerName) ? "-" : customerName.Trim();
        return new ReportPrintDocument(
            DocumentJobName: $"出库对账汇总表-{safeCustomer}",
            CompanyTitle: companyTitle,
            ReportSubtitle: $"客户出库明细汇总对账表（{(isMaterial ? "按物料汇总" : "按单据汇总")}）",
            MetaLeft: $"对账客户：{safeCustomer}",
            MetaCenter: $"对账周期：{startDate} 至 {endDate}",
            MetaRight: $"统计汇总：{snapshot.OrderCount} 单 / {snapshot.MaterialKindCount} 种物料 / {snapshot.Records.Count} 条明细",
            Columns: columns,
            Rows: printRows,
            TotalLabel: "总计",
            TotalWordsText: canViewPrice ? $"大写金额：人民币{snapshot.ChineseUpperAmount}" : $"合计明细：{snapshot.OrderCount} 单 / {snapshot.MaterialKindCount} 种物料",
            TotalQuantityText: snapshot.UnitSummaryText,
            TotalAmountText: canViewPrice ? $"¥{OutboundDomainHelper.FormatMoney3(snapshot.TotalAmount)}" : string.Empty,
            FooterLeft: $"制表单位：{companyTitle}",
            FooterCenter: "客户确认（签字/盖章）：______________________",
            FooterRight: $"打印日期：{BeijingTime.FormatDate(BeijingTime.Today)}");
    }

    private static string SanitizeFileNamePart(string value)
    {
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            value = value.Replace(ch, '_');
        }
        return value;
    }

    private sealed class RecordComparer : IComparer<OutboundOrderRecord>
    {
        public static readonly RecordComparer Instance = new();

        public int Compare(OutboundOrderRecord? x, OutboundOrderRecord? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            var rx = x.ReceiptDate > 0 ? x.ReceiptDate : long.MaxValue;
            var ry = y.ReceiptDate > 0 ? y.ReceiptDate : long.MaxValue;
            var c = rx.CompareTo(ry);
            if (c != 0) return c;

            c = string.CompareOrdinal(x.EffectiveOrderCode, y.EffectiveOrderCode);
            if (c != 0) return c;

            return x.Index.CompareTo(y.Index);
        }
    }
}
