using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Printing;

namespace ZhengshiWMS.Core.Services;

public enum InboundReportSide
{
    Supplier,
    Customer
}

public enum InboundReportViewMode
{
    ByMaterial,
    ByOrder
}

public sealed record InboundReportRowModel(
    int GroupIndex,
    bool IsGroupFirst,
    bool IsGroupEnd,
    int GroupRowSpan,
    string ReceiptCode,
    string ReceiptType,
    string PartnerName,
    string ReceivingDateText,
    string Model,
    string Name,
    string Specification,
    string Unit,
    decimal Price,
    string TaxMode,
    decimal Quantity,
    decimal LineAmount,
    decimal BillableAmount,
    decimal GroupTotalQuantity,
    decimal GroupTotalAmount,
    decimal GroupTotalBillable,
    bool CanViewPrice)
{
    public bool IsUnpriced => Price <= 0m;
    public string TaxModeText => CanViewPrice ? TaxModes.Label(TaxMode) : string.Empty;
    public string GroupIndexText => IsGroupFirst ? GroupIndex.ToString() : string.Empty;
    public string PriceText => CanViewPrice ? OutboundDomainHelper.FormatPrecisionMoney(Price) : string.Empty;
    public string QuantityText => OutboundDomainHelper.FormatQty(Quantity);
    public string LineAmountText => CanViewPrice ? OutboundDomainHelper.FormatPrecisionMoney(LineAmount) : string.Empty;
    public string BillableAmountText => CanViewPrice ? OutboundDomainHelper.FormatPrecisionMoney(BillableAmount) : string.Empty;
    public string GroupTotalQuantityText => IsGroupFirst ? OutboundDomainHelper.FormatQty(GroupTotalQuantity) : string.Empty;
    public string GroupTotalAmountText => CanViewPrice && IsGroupFirst ? $"¥{OutboundDomainHelper.FormatPrecisionMoney(GroupTotalAmount)}" : string.Empty;
    public string GroupTotalBillableText => CanViewPrice && IsGroupFirst ? $"¥{OutboundDomainHelper.FormatPrecisionMoney(GroupTotalBillable)}" : string.Empty;
}

public sealed record InboundReportSnapshot(
    IReadOnlyList<InboundSummaryRecord> Records,
    IReadOnlyList<IReadOnlyList<InboundSummaryRecord>> MaterialGroups,
    IReadOnlyList<IReadOnlyList<InboundSummaryRecord>> OrderGroups,
    int OrderCount,
    int MaterialKindCount,
    int UnpricedLineCount,
    decimal TotalQuantity,
    decimal TotalAmount,
    decimal TotalBillableAmount,
    string UnitSummaryText,
    string ChineseUpperAmount);

/// <summary>
/// 入库报表聚合、1:1 Excel 导出模型与 A4 横向打印文档构建器（完全对齐 web/src/views/inbound/report/index.vue）。
/// 严格执行 canViewPrice 权限隔离：无价格权限时列表、Excel 与打印稿完全隐藏单价、计税、金额与开票池列。
/// </summary>
public static class InboundReportBuilder
{
    public static InboundReportSnapshot Analyze(IReadOnlyList<InboundSummaryRecord>? records)
    {
        var list = records ?? [];

        var materialGroups = list
            .GroupBy(r => $"{(string.IsNullOrWhiteSpace(r.MaterialId) ? r.Name : r.MaterialId)}|{r.Model}|{r.Unit}", StringComparer.Ordinal)
            .Select(g => (IReadOnlyList<InboundSummaryRecord>)g.OrderBy(r => r, RecordComparer.Instance).ToList())
            .OrderBy(g => g[0].Model ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(g => g[0].Name ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(g => g[0].Specification ?? string.Empty, StringComparer.Ordinal)
            .ToList();

        var sortedAll = list.OrderBy(r => r, RecordComparer.Instance).ToList();
        var orderGroups = sortedAll
            .GroupBy(r => r.Code ?? string.Empty, StringComparer.Ordinal)
            .Select(g => (IReadOnlyList<InboundSummaryRecord>)g.OrderBy(r => r, RecordComparer.Instance).ToList())
            .ToList();

        decimal totalQty = 0m;
        decimal totalAmt = 0m;
        decimal totalBillable = 0m;
        var unpriced = 0;
        var unitMap = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var unitOrder = new List<string>();

        foreach (var r in list)
        {
            totalQty += r.Quantity;
            totalAmt += r.Quantity * r.Price;
            totalBillable += r.BillableAmount;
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

        return new InboundReportSnapshot(
            list,
            materialGroups,
            orderGroups,
            orderGroups.Count,
            materialGroups.Count,
            unpriced,
            totalQty,
            totalAmt,
            totalBillable,
            unitSummary,
            MoneyPrecision.ToChineseUpper(totalAmt));
    }

    public static string ResolveCompanyTitle(
        string? filterEntityName,
        IReadOnlyList<InboundSummaryRecord>? records,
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
        return !string.IsNullOrWhiteSpace(accountCompanyName)
            ? accountCompanyName.Trim()
            : "诸城市双喜机械有限公司";
    }

    public static string ResolveTypeScopeLabel(InboundReportSide side, string? selectedType)
    {
        if (side == InboundReportSide.Customer) return InboundTypes.Return;
        return string.IsNullOrWhiteSpace(selectedType) ? "采购入库 / 外协入库" : selectedType.Trim();
    }

    public static List<InboundReportRowModel> BuildDisplayRows(
        InboundReportSnapshot snapshot,
        InboundReportViewMode mode,
        bool canViewPrice)
    {
        var groups = mode == InboundReportViewMode.ByMaterial ? snapshot.MaterialGroups : snapshot.OrderGroups;
        var rows = new List<InboundReportRowModel>(snapshot.Records.Count);

        for (var gIdx = 0; gIdx < groups.Count; gIdx++)
        {
            var group = groups[gIdx];
            var gQty = group.Sum(r => r.Quantity);
            var gAmt = canViewPrice ? group.Sum(r => r.Quantity * r.Price) : 0m;
            var gBillable = canViewPrice ? group.Sum(r => r.BillableAmount) : 0m;

            for (var rIdx = 0; rIdx < group.Count; rIdx++)
            {
                var r = group[rIdx];
                rows.Add(new InboundReportRowModel(
                    GroupIndex: gIdx + 1,
                    IsGroupFirst: rIdx == 0,
                    IsGroupEnd: rIdx == group.Count - 1,
                    GroupRowSpan: group.Count,
                    ReceiptCode: r.Code,
                    ReceiptType: r.Type,
                    PartnerName: r.PartnerName,
                    ReceivingDateText: BeijingTime.FormatDate(r.ReceivingDate),
                    Model: r.Model,
                    Name: r.Name,
                    Specification: r.Specification,
                    Unit: r.Unit,
                    Price: canViewPrice ? r.Price : 0m,
                    TaxMode: canViewPrice ? r.TaxMode : string.Empty,
                    Quantity: r.Quantity,
                    LineAmount: canViewPrice ? r.Quantity * r.Price : 0m,
                    BillableAmount: canViewPrice ? r.BillableAmount : 0m,
                    GroupTotalQuantity: gQty,
                    GroupTotalAmount: gAmt,
                    GroupTotalBillable: gBillable,
                    CanViewPrice: canViewPrice));
            }
        }

        return rows;
    }

    public static string BuildDefaultExcelFileName(
        InboundReportSide side,
        string? partnerName,
        InboundReportViewMode mode,
        string startDate,
        string endDate)
    {
        var prefix = side == InboundReportSide.Customer ? "退货入库报表" : "入库报表";
        var modeLabel = mode == InboundReportViewMode.ByMaterial ? "按物料" : "按单据";
        var partnerPart = string.IsNullOrWhiteSpace(partnerName) ? string.Empty : $"{SanitizeFileNamePart(partnerName.Trim())}-";
        return $"{prefix}-{partnerPart}{modeLabel}-{startDate}-{endDate}.xlsx";
    }

    /// <summary>
    /// 1:1 复刻 Web 端入库报表 Excel 导出（含价格 15 列 / 无价格 10 列，分组纵向合并 + 黄底总计行）。
    /// </summary>
    public static ExcelTableSheet BuildExcelSheet(
        InboundReportSnapshot snapshot,
        InboundReportSide side,
        InboundReportViewMode mode,
        string companyTitle,
        string? partnerName,
        string? selectedType,
        string startDate,
        string endDate,
        bool canViewPrice)
    {
        var isMaterial = mode == InboundReportViewMode.ByMaterial;
        var isCustomer = side == InboundReportSide.Customer;
        var groups = isMaterial ? snapshot.MaterialGroups : snapshot.OrderGroups;
        var sheetName = isMaterial ? "按物料导出" : "按单据导出";

        string[] headers = canViewPrice
            ? ["序号", "产品型号", "物料名称", "规格", "入库日期", "入库单号", "类型", "往来单位", "单价", "计税", "数量", "小计数量", "金额", "小计金额", "入开票池金额"]
            : ["序号", "产品型号", "物料名称", "规格", "入库日期", "入库单号", "类型", "往来单位", "数量", "小计数量"];

        double?[] widths = canViewPrice
            ? [8, 22, 18, 22, 13, 19, 11, 22, 12, 9, 11, 12, 13, 13, 14]
            : [8, 22, 18, 22, 13, 19, 11, 22, 12, 12];

        string?[] formats = canViewPrice
            ? [null, null, null, null, null, null, null, null, "#,##0.000", null, "#,##0.###", "#,##0.###", "#,##0.000", "#,##0.000", "#,##0.000"]
            : [null, null, null, null, null, null, null, null, "#,##0.###", "#,##0.###"];

        ExcelTextAlign?[] aligns = canViewPrice
            ? [
                ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center,
                ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center,
                ExcelTextAlign.Right, ExcelTextAlign.Center, ExcelTextAlign.Right, ExcelTextAlign.Right,
                ExcelTextAlign.Right, ExcelTextAlign.Right, ExcelTextAlign.Right
            ]
            : [
                ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center,
                ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center,
                ExcelTextAlign.Right, ExcelTextAlign.Right
            ];

        int[] mergeCols = isMaterial
            ? (canViewPrice ? [0, 1, 2, 3, 11, 13, 14] : [0, 1, 2, 3, 9])
            : (canViewPrice ? [0, 4, 5, 6, 7, 11, 13, 14] : [0, 4, 5, 6, 7, 9]);

        var rows = new List<IReadOnlyList<object?>>(snapshot.Records.Count);
        var merges = new List<ExcelCellMerge>();
        var rowCursor = 0;

        for (var gIdx = 0; gIdx < groups.Count; gIdx++)
        {
            var group = groups[gIdx];
            var startRow = rowCursor;
            var gQty = group.Sum(r => r.Quantity);
            var gAmt = group.Sum(r => r.Quantity * r.Price);
            var gBillable = group.Sum(r => r.BillableAmount);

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
                        BeijingTime.FormatDate(r.ReceivingDate),
                        r.Code,
                        r.Type,
                        r.PartnerName,
                        r.Price,
                        TaxModes.Label(r.TaxMode),
                        r.Quantity,
                        gQty,
                        r.Quantity * r.Price,
                        gAmt,
                        gBillable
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
                        BeijingTime.FormatDate(r.ReceivingDate),
                        r.Code,
                        r.Type,
                        r.PartnerName,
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

        ExcelSummaryRow summaryRow = canViewPrice
            ? new ExcelSummaryRow(
                Values:
                [
                    "总计",
                    $"共 {snapshot.OrderCount} 单 · {snapshot.MaterialKindCount} 种物料 · 大写：人民币{snapshot.ChineseUpperAmount}",
                    null, null, null, null, null, null, null, null, null,
                    snapshot.TotalQuantity,
                    null,
                    snapshot.TotalAmount,
                    snapshot.TotalBillableAmount
                ],
                ColumnMerges: [(1, 10)],
                ColumnNumberFormats: new Dictionary<int, string>
                {
                    [11] = "#,##0.###",
                    [13] = "#,##0.000",
                    [14] = "#,##0.000"
                },
                ColumnAlignments: new Dictionary<int, ExcelTextAlign>
                {
                    [0] = ExcelTextAlign.Center,
                    [1] = ExcelTextAlign.Left,
                    [11] = ExcelTextAlign.Right,
                    [13] = ExcelTextAlign.Right,
                    [14] = ExcelTextAlign.Right
                })
            : new ExcelSummaryRow(
                Values:
                [
                    "总计",
                    $"共 {snapshot.OrderCount} 单 · {snapshot.MaterialKindCount} 种物料",
                    null, null, null, null, null, null, null,
                    snapshot.TotalQuantity
                ],
                ColumnMerges: [(1, 8)],
                ColumnNumberFormats: new Dictionary<int, string>
                {
                    [9] = "#,##0.###"
                },
                ColumnAlignments: new Dictionary<int, ExcelTextAlign>
                {
                    [0] = ExcelTextAlign.Center,
                    [1] = ExcelTextAlign.Left,
                    [9] = ExcelTextAlign.Right
                });

        var partnerLabel = isCustomer ? "退货客户" : "对账供应商";
        var partnerVal = !string.IsNullOrWhiteSpace(partnerName)
            ? partnerName.Trim()
            : (isCustomer ? "全部客户" : "全部供应商");
        var typeScope = ResolveTypeScopeLabel(side, selectedType);

        return new ExcelTableSheet(
            SheetName: sheetName,
            TitleBanner: $"{companyTitle}（{startDate} 至 {endDate}）",
            SubtitleBanner: $"{partnerLabel}：{partnerVal}    ｜    单据类型：{typeScope}",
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
    /// 1:1 复刻 Web 端入库报表 A4 横向打印文档（含价格 13 列 / 无价格 9 列，严格权限隔离）。
    /// </summary>
    public static ReportPrintDocument BuildPrintDocument(
        InboundReportSnapshot snapshot,
        InboundReportSide side,
        InboundReportViewMode mode,
        string companyTitle,
        string? partnerName,
        string? selectedType,
        string startDate,
        string endDate,
        bool canViewPrice)
    {
        var isMaterial = mode == InboundReportViewMode.ByMaterial;
        var isCustomer = side == InboundReportSide.Customer;
        var groups = isMaterial ? snapshot.MaterialGroups : snapshot.OrderGroups;
        var typeScope = ResolveTypeScopeLabel(side, selectedType);
        var sheetLabel = isCustomer ? "客户退货入库明细汇总表" : "供应商入库明细汇总对账表";
        var partnerLabel = isCustomer ? "退货客户" : "对账供应商";
        var partnerDisplay = !string.IsNullOrWhiteSpace(partnerName)
            ? partnerName.Trim()
            : (isCustomer ? "全部客户" : "全部供应商");

        ReportPrintColumn[] columns;
        if (isMaterial)
        {
            columns = canViewPrice
                ? [
                    new("序", 3.5, ReportCellAlign.Center),
                    new("产品型号", 11.0, ReportCellAlign.Left),
                    new("物料名称", 9.5, ReportCellAlign.Left),
                    new("规格", 10.0, ReportCellAlign.Left),
                    new("入库日期", 7.5, ReportCellAlign.Center),
                    new("入库单号", 11.0, ReportCellAlign.Center),
                    new("往来单位", 10.0, ReportCellAlign.Left),
                    new("单价", 6.5, ReportCellAlign.Right),
                    new("计税", 4.0, ReportCellAlign.Center),
                    new("数量", 5.5, ReportCellAlign.Right),
                    new("小计数量", 6.0, ReportCellAlign.Right),
                    new("金额", 7.0, ReportCellAlign.Right),
                    new("小计金额", 8.5, ReportCellAlign.Right)
                ]
                : [
                    new("序", 4.5, ReportCellAlign.Center),
                    new("产品型号", 14.0, ReportCellAlign.Left),
                    new("物料名称", 13.0, ReportCellAlign.Left),
                    new("规格", 13.5, ReportCellAlign.Left),
                    new("入库日期", 9.0, ReportCellAlign.Center),
                    new("入库单号", 14.0, ReportCellAlign.Center),
                    new("往来单位", 14.0, ReportCellAlign.Left),
                    new("数量", 9.0, ReportCellAlign.Right),
                    new("小计数量", 9.0, ReportCellAlign.Right)
                ];
        }
        else
        {
            columns = canViewPrice
                ? [
                    new("序", 3.5, ReportCellAlign.Center),
                    new("入库单号", 11.0, ReportCellAlign.Center),
                    new("入库日期", 7.5, ReportCellAlign.Center),
                    new("往来单位", 10.0, ReportCellAlign.Left),
                    new("产品型号", 11.0, ReportCellAlign.Left),
                    new("物料名称", 9.5, ReportCellAlign.Left),
                    new("规格", 10.0, ReportCellAlign.Left),
                    new("单价", 6.5, ReportCellAlign.Right),
                    new("计税", 4.0, ReportCellAlign.Center),
                    new("数量", 5.5, ReportCellAlign.Right),
                    new("本单数量", 6.0, ReportCellAlign.Right),
                    new("金额", 7.0, ReportCellAlign.Right),
                    new("本单金额", 8.5, ReportCellAlign.Right)
                ]
                : [
                    new("序", 4.5, ReportCellAlign.Center),
                    new("入库单号", 14.0, ReportCellAlign.Center),
                    new("入库日期", 9.0, ReportCellAlign.Center),
                    new("往来单位", 14.0, ReportCellAlign.Left),
                    new("产品型号", 14.0, ReportCellAlign.Left),
                    new("物料名称", 13.0, ReportCellAlign.Left),
                    new("规格", 13.5, ReportCellAlign.Left),
                    new("数量", 9.0, ReportCellAlign.Right),
                    new("本单数量", 9.0, ReportCellAlign.Right)
                ];
        }

        var printRows = new List<ReportPrintRow>(snapshot.Records.Count);
        for (var gIdx = 0; gIdx < groups.Count; gIdx++)
        {
            var group = groups[gIdx];
            var len = group.Count;
            var gQty = group.Sum(r => r.Quantity);
            var gAmt = group.Sum(r => r.Quantity * r.Price);
            var gBillable = group.Sum(r => r.BillableAmount);
            var gQtyText = OutboundDomainHelper.FormatQty(gQty);
            var billDiff = Math.Abs(gBillable - gAmt) > 0.0009m;
            var gAmtText = billDiff
                ? $"¥{OutboundDomainHelper.FormatPrecisionMoney(gAmt)} (票¥{OutboundDomainHelper.FormatPrecisionMoney(gBillable)})"
                : $"¥{OutboundDomainHelper.FormatPrecisionMoney(gAmt)}";

            for (var rIdx = 0; rIdx < len; rIdx++)
            {
                var r = group[rIdx];
                var first = rIdx == 0;
                var last = rIdx == len - 1;
                var lineAmt = r.Quantity * r.Price;
                var taxLabel = TaxModes.Label(r.TaxMode);

                ReportPrintCell SpanCell(string text, bool bold = false)
                    => first
                        ? new ReportPrintCell(text, Bold: bold, RowSpan: len, IsCoveredBySpan: false)
                        : new ReportPrintCell(string.Empty, Bold: bold, RowSpan: 1, IsCoveredBySpan: true);

                var cells = new List<ReportPrintCell>(columns.Length);
                if (isMaterial)
                {
                    cells.Add(SpanCell((gIdx + 1).ToString()));
                    cells.Add(SpanCell(r.Model, bold: true));
                    cells.Add(SpanCell(r.Name));
                    cells.Add(SpanCell(r.Specification));
                    cells.Add(new(BeijingTime.FormatDate(r.ReceivingDate)));
                    cells.Add(new(r.Code));
                    cells.Add(new(r.PartnerName));
                }
                else
                {
                    cells.Add(SpanCell((gIdx + 1).ToString()));
                    cells.Add(SpanCell(r.Code, bold: true));
                    cells.Add(SpanCell(BeijingTime.FormatDate(r.ReceivingDate)));
                    cells.Add(SpanCell(r.PartnerName));
                    cells.Add(new(r.Model, Bold: true));
                    cells.Add(new(r.Name));
                    cells.Add(new(r.Specification));
                }

                if (canViewPrice)
                {
                    cells.Add(new(OutboundDomainHelper.FormatPrecisionMoney(r.Price)));
                    cells.Add(new(taxLabel));
                    cells.Add(new(OutboundDomainHelper.FormatQty(r.Quantity)));
                    cells.Add(SpanCell(gQtyText, bold: true));
                    cells.Add(new(OutboundDomainHelper.FormatPrecisionMoney(lineAmt)));
                    cells.Add(SpanCell(gAmtText, bold: true));
                }
                else
                {
                    cells.Add(new(OutboundDomainHelper.FormatQty(r.Quantity)));
                    cells.Add(SpanCell(gQtyText, bold: true));
                }

                printRows.Add(new ReportPrintRow(cells, IsGroupEnd: last));
            }
        }

        var totalWords = canViewPrice
            ? $"大写金额：人民币{snapshot.ChineseUpperAmount} ｜ 入开票池：¥{OutboundDomainHelper.FormatMoney3(snapshot.TotalBillableAmount)}"
            : $"共 {snapshot.OrderCount} 单 · {snapshot.MaterialKindCount} 种物料";

        return new ReportPrintDocument(
            DocumentJobName: $"{sheetLabel}-{partnerDisplay}",
            CompanyTitle: companyTitle,
            ReportSubtitle: $"{sheetLabel}（{(isMaterial ? "按物料汇总" : "按单据汇总")} · {typeScope}）",
            MetaLeft: $"{partnerLabel}：{partnerDisplay}",
            MetaCenter: $"统计周期：{startDate} 至 {endDate}",
            MetaRight: $"统计汇总：{snapshot.OrderCount} 单 / {snapshot.MaterialKindCount} 种物料 / {snapshot.Records.Count} 条明细",
            Columns: columns,
            Rows: printRows,
            TotalLabel: "总计",
            TotalWordsText: totalWords,
            TotalQuantityText: snapshot.UnitSummaryText,
            TotalAmountText: canViewPrice ? $"¥{OutboundDomainHelper.FormatMoney3(snapshot.TotalAmount)}" : string.Empty,
            FooterLeft: $"制表单位：{companyTitle}",
            FooterCenter: $"{(isCustomer ? "客户确认" : "供应商确认")}（签字/盖章）：______________________",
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

    private sealed class RecordComparer : IComparer<InboundSummaryRecord>
    {
        public static readonly RecordComparer Instance = new();

        public int Compare(InboundSummaryRecord? x, InboundSummaryRecord? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            var rx = x.ReceivingDate > 0 ? x.ReceivingDate : long.MaxValue;
            var ry = y.ReceivingDate > 0 ? y.ReceivingDate : long.MaxValue;
            var c = rx.CompareTo(ry);
            if (c != 0) return c;

            c = string.CompareOrdinal(x.Code, y.Code);
            if (c != 0) return c;

            return x.Index.CompareTo(y.Index);
        }
    }
}
