using System.Globalization;
using System.Text.RegularExpressions;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;

namespace ZhengshiWMS.Core.Services;

public enum AcceptanceDueAlertKind
{
    None,
    Overdue,
    DueSoon
}

/// <summary>
/// 往来伙伴与客户财务领域工具（纯托管逻辑，与后端 customer/documents、partner_finance、reconciliation 1:1 对齐）。
/// </summary>
public static partial class FinanceDomainHelper
{
    public const decimal MaxFinanceDocumentAmount = 9_999_999_999.99m;
    public const int MaxAttachmentsPerGroup = 10;

    [GeneratedRegex(@"^1[3-9]\d{9}$")]
    private static partial Regex MobileRegex();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();

    public static bool IsValidMobile(string? mobile)
        => !string.IsNullOrWhiteSpace(mobile) && MobileRegex().IsMatch(mobile.Trim());

    public static bool IsValidMobileOrEmpty(string? mobile)
        => string.IsNullOrWhiteSpace(mobile) || MobileRegex().IsMatch(mobile.Trim());

    public static bool IsValidEmailOrEmpty(string? email)
        => string.IsNullOrWhiteSpace(email) || EmailRegex().IsMatch(email.Trim());

    public static string FormatManagerContact(string? manager, string? contact)
    {
        var m = (manager ?? string.Empty).Trim();
        var c = (contact ?? string.Empty).Trim();
        if (m.Length == 0 && c.Length == 0) return "—";
        if (m.Length == 0) return c;
        if (c.Length == 0) return m;
        return $"{m} / {c}";
    }

    public static string FormatMoney4(decimal value)
        => $"¥{Math.Round(value, 4, MidpointRounding.AwayFromZero):N4}";

    public static string FormatMoney2(decimal value)
        => $"¥{MoneyPrecision.RoundMoney(value):N2}";

    public static bool HasAtMostDecimals(decimal value, int maxDecimals)
    {
        if (maxDecimals < 0) return false;
        return value == Math.Round(value, maxDecimals, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// 与 web/src/views/finance/components/document-utils.ts 与后端整数分舍入完全一致的税额试算。
    /// </summary>
    public static decimal ComputeInvoiceTax(decimal amountExcludingTax, decimal taxRatePercent)
    {
        if (Math.Abs(amountExcludingTax) > MaxFinanceDocumentAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amountExcludingTax), $"不含税金额超出允许上限 {MaxFinanceDocumentAmount:N2}。");
        }
        if (taxRatePercent < 0m || taxRatePercent > 100m)
        {
            throw new ArgumentOutOfRangeException(nameof(taxRatePercent), "税率必须在 0 ～ 100 之间。");
        }
        var netCents = MoneyPrecision.ToCents(amountExcludingTax);
        var rateHundredths = (long)Math.Round(taxRatePercent * 100m, 0, MidpointRounding.AwayFromZero);
        var raw = checked((decimal)netCents * rateHundredths);
        var taxCents = (long)Math.Round(raw / 10000m, 0, MidpointRounding.AwayFromZero);
        return MoneyPrecision.FromCents(taxCents);
    }

    public static decimal ComputeInvoiceTotal(decimal amountExcludingTax, decimal taxAmount)
    {
        if (Math.Abs(amountExcludingTax) > MaxFinanceDocumentAmount || Math.Abs(taxAmount) > MaxFinanceDocumentAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amountExcludingTax), $"金额超出允许上限 {MaxFinanceDocumentAmount:N2}。");
        }
        var totalCents = checked(MoneyPrecision.ToCents(amountExcludingTax) + MoneyPrecision.ToCents(taxAmount));
        return MoneyPrecision.FromCents(totalCents);
    }

    public static string? ValidateInvoiceAmounts(decimal amountExcludingTax, decimal taxRatePercent, decimal taxAmount, out decimal totalAmount)
    {
        totalAmount = 0m;
        if (amountExcludingTax <= 0m)
        {
            return "不含税金额必须大于 0。";
        }
        if (amountExcludingTax > MaxFinanceDocumentAmount)
        {
            return $"不含税金额不能超过 {MaxFinanceDocumentAmount:N2}。";
        }
        if (!HasAtMostDecimals(amountExcludingTax, 2))
        {
            return "不含税金额最多保留 2 位小数。";
        }
        if (taxRatePercent < 0m || taxRatePercent > 100m || !HasAtMostDecimals(taxRatePercent, 2))
        {
            return "税率必须在 0 ～ 100 之间且最多 2 位小数。";
        }
        if (taxAmount < 0m || taxAmount > MaxFinanceDocumentAmount || !HasAtMostDecimals(taxAmount, 2))
        {
            return $"税额不能为负数、不能超过 {MaxFinanceDocumentAmount:N2} 且最多保留 2 位小数。";
        }

        totalAmount = ComputeInvoiceTotal(amountExcludingTax, taxAmount);
        if (totalAmount <= 0m || totalAmount > MaxFinanceDocumentAmount)
        {
            return $"价税合计必须大于 0 且不超过 {MaxFinanceDocumentAmount:N2}。";
        }
        return null;
    }

    public static string? ValidateAcceptanceDates(string? issueDateYmd, string? receivedDateYmd, string? dueDateYmd)
    {
        if (!BeijingTime.TryParseDate(issueDateYmd, out var issue))
        {
            return "请选择有效的出票日期（YYYY-MM-DD）。";
        }
        if (!BeijingTime.TryParseDate(receivedDateYmd, out var received))
        {
            return "请选择有效的收票日期（YYYY-MM-DD）。";
        }
        if (!BeijingTime.TryParseDate(dueDateYmd, out var due))
        {
            return "请选择有效的到期日期（YYYY-MM-DD）。";
        }
        if (received < issue)
        {
            return "收票日期不能早于出票日期。";
        }
        if (due < issue)
        {
            return "到期日期不能早于出票日期。";
        }
        return null;
    }

    public static string? ValidateRedemptionDate(string? redemptionDateYmd, long receivedDateUnix)
    {
        if (!BeijingTime.TryParseDate(redemptionDateYmd, out var redemption))
        {
            return "请选择有效的到账日期（YYYY-MM-DD）。";
        }
        if (receivedDateUnix > 0)
        {
            var received = DateOnly.FromDateTime(BeijingTime.FromUnix(receivedDateUnix));
            if (redemption < received)
            {
                return $"到账日期不能早于收票日期（{received:yyyy-MM-dd}）。";
            }
        }
        return null;
    }

    public static AcceptanceDueAlertKind EvaluateAcceptanceDueAlert(string? status, long dueDateUnix, DateTimeOffset? now = null)
    {
        if (!string.Equals(status?.Trim(), FinanceDocumentStatuses.Pending, StringComparison.Ordinal) || dueDateUnix <= 0)
        {
            return AcceptanceDueAlertKind.None;
        }

        var current = TimeZoneInfo.ConvertTime(now ?? DateTimeOffset.UtcNow, BeijingTime.Zone);
        var todayStart = BeijingTime.StartOfDayUnix(current.Date);
        var dueDay = BeijingTime.FromUnix(dueDateUnix).Date;
        var dueDayEnd = BeijingTime.EndOfDayUnix(dueDay);

        if (dueDayEnd < current.ToUnixTimeSeconds())
        {
            return AcceptanceDueAlertKind.Overdue;
        }
        var sevenDaysCutoff = todayStart + 7 * 86400L;
        if (dueDayEnd < sevenDaysCutoff)
        {
            return AcceptanceDueAlertKind.DueSoon;
        }
        return AcceptanceDueAlertKind.None;
    }

    public static string AcceptanceDueAlertLabel(AcceptanceDueAlertKind kind) => kind switch
    {
        AcceptanceDueAlertKind.Overdue => "已逾期",
        AcceptanceDueAlertKind.DueSoon => "7日内到期",
        _ => "正常"
    };

    public static string AcceptanceStatusLabel(string? status) => (status?.Trim()) switch
    {
        FinanceDocumentStatuses.Pending => "待到账",
        FinanceDocumentStatuses.Redeemed => "已到账",
        FinanceDocumentStatuses.Voided => "已作废",
        _ => string.IsNullOrWhiteSpace(status) ? "-" : status.Trim()
    };

    public static string InvoiceStatusLabel(string? status) => (status?.Trim()) switch
    {
        FinanceDocumentStatuses.Active => "有效",
        FinanceDocumentStatuses.Voided => "已作废",
        _ => string.IsNullOrWhiteSpace(status) ? "-" : status.Trim()
    };

    public static string DocumentHistoryActionLabel(string? action) => (action?.Trim()) switch
    {
        "create" => "登记",
        "update" or "edit" => "修改",
        "redeem" => "确认到账",
        "reverse" => "撤销到账",
        "link_payment" => "关联已有回款",
        "void" => "作废",
        _ => string.IsNullOrWhiteSpace(action) ? "-" : action.Trim()
    };

    public static string TransactionStatusLabel(string? status) => (status?.Trim()) switch
    {
        "" or "confirmed" => "已确认",
        "draft" => "草稿",
        "reversed" => "已撤销",
        "voided" => "已作废",
        _ => status!.Trim()
    };

    public static string CustomerTransactionSourceLabel(string? sourceType) => (sourceType?.Trim()) switch
    {
        "customer_acceptance" => "承兑兑付",
        "opening" => "期初余额",
        "outbound_order" => "出库单",
        "inbound_return" => "入库退货",
        "payment" => "人工回款",
        "manual_adjustment" => "人工调整",
        "system_recount" => "系统重算",
        _ => string.IsNullOrWhiteSpace(sourceType) ? "手工记账" : sourceType.Trim()
    };

    public static string PartnerTransactionSourceLabel(string? sourceType) => (sourceType?.Trim()) switch
    {
        "inbound_receipt" => "入库核价",
        "manual" or "" => "手工记账",
        _ => sourceType!.Trim()
    };

    public static string SupplierLevelLabel(int level) => level switch
    {
        1 => "一级",
        2 => "二级",
        3 => "三级",
        > 0 => $"{level}级",
        _ => "-"
    };

    /// <summary>
    /// 将逗号/换行/顿号分隔的关联单号字符串解析为清洗去重后的列表。
    /// </summary>
    public static List<string> ParseRelatedCodes(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return [];
        }
        var parts = rawText.Split([',', '，', '、', ';', '；', '\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var p in parts)
        {
            var trimmed = p.Trim();
            if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }
        return result;
    }

    public static List<string> SplitAnnexString(string? annex)
    {
        if (string.IsNullOrWhiteSpace(annex))
        {
            return [];
        }
        return annex
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    public static string FormatOperatingEntityDisplay(string? shortName, string? fullName)
    {
        if (!string.IsNullOrWhiteSpace(shortName)) return shortName.Trim();
        if (!string.IsNullOrWhiteSpace(fullName)) return fullName.Trim();
        return "—";
    }

    /// <summary>
    /// 构造发票差额对账的 ClosedXML 双工作表导出（汇总表 + 按月时间轴明细表）。
    /// </summary>
    public static IReadOnlyList<ExcelTableSheet> BuildReconciliationExportSheets(
        InvoiceReconciliationData data,
        string? dateStart,
        string? dateEnd,
        string? entityName)
    {
        var isSupplier = string.Equals(data.Side, FinanceDocumentStatuses.SideSupplier, StringComparison.OrdinalIgnoreCase);
        var partnerCol = isSupplier ? "供应商" : "客户";
        var bizCol = isSupplier ? "本期采购/外协含税实收" : "本期已签收含税出库(扣退货)";
        var invCol = isSupplier ? "本期有效进项发票" : "本期有效销项发票";
        var gapCol = isSupplier ? "期末未收票差额" : "期末待开票差额";
        var title = isSupplier ? "供应商进项发票差额对账汇总" : "客户销项发票差额对账汇总";
        var rangeText = string.IsNullOrWhiteSpace(dateStart) && string.IsNullOrWhiteSpace(dateEnd)
            ? "全部期间"
            : $"{(string.IsNullOrWhiteSpace(dateStart) ? "期初" : dateStart)} 至 {(string.IsNullOrWhiteSpace(dateEnd) ? "至今" : dateEnd)}";
        var subtitle = $"对账期间：{rangeText}    我方经营主体：{(string.IsNullOrWhiteSpace(entityName) ? "全部主体" : entityName)}    导出时间：{BeijingTime.Now:yyyy-MM-dd HH:mm}";

        var summaryRows = new List<IReadOnlyList<object?>>();
        foreach (var p in data.List)
        {
            summaryRows.Add(
            [
                p.PartnerName,
                FormatOperatingEntityDisplay(p.OperatingEntityShortName, p.OperatingEntityName),
                TaxModes.PartnerLabel(p.DefaultTaxMode),
                p.OpeningAsOfDate > 0 ? BeijingTime.FormatDate(p.OpeningAsOfDate) : "-",
                MoneyPrecision.RoundMoney(p.OpeningBalance),
                MoneyPrecision.RoundMoney(p.RangeStartBalance),
                MoneyPrecision.RoundMoney(p.PeriodBusinessAmount),
                MoneyPrecision.RoundMoney(p.PeriodInvoiceAmount),
                MoneyPrecision.RoundMoney(p.ClosingGap),
                p.UnpricedCount,
                p.ReconciledUntilDate > 0 ? BeijingTime.FormatDate(p.ReconciledUntilDate) : "-"
            ]);
        }

        var summarySheet = new ExcelTableSheet(
            SheetName: "发票差额汇总",
            TitleBanner: title,
            SubtitleBanner: subtitle,
            Headers:
            [
                partnerCol, "我方主体", "默认计税", "期初截点", "期初差额",
                "区间期初", bizCol, invCol, gapCol, "未定价项", "已对账截至"
            ],
            Rows: summaryRows,
            ColumnNumberFormats:
            [
                null, null, null, null, "#,##0.00",
                "#,##0.00", "#,##0.00", "#,##0.00", "#,##0.00", "0", null
            ],
            ColumnAlignments:
            [
                ExcelTextAlign.Left, ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Right,
                ExcelTextAlign.Right, ExcelTextAlign.Right, ExcelTextAlign.Right, ExcelTextAlign.Right, ExcelTextAlign.Center, ExcelTextAlign.Center
            ],
            SummaryRow: new ExcelSummaryRow(
                Values:
                [
                    $"合计（共 {data.Summary.PartnerCount} 家）", "", "", "",
                    MoneyPrecision.RoundMoney(data.Summary.TotalOpeningBalance),
                    MoneyPrecision.RoundMoney(data.List.Sum(p => p.RangeStartBalance)),
                    MoneyPrecision.RoundMoney(data.Summary.TotalBusinessAmount),
                    MoneyPrecision.RoundMoney(data.Summary.TotalInvoiceAmount),
                    MoneyPrecision.RoundMoney(data.Summary.TotalClosingGap),
                    data.Summary.TotalUnpricedCount,
                    ""
                ],
                ColumnMerges: [(0, 3)],
                ColumnNumberFormats: new Dictionary<int, string>
                {
                    [4] = "#,##0.00",
                    [5] = "#,##0.00",
                    [6] = "#,##0.00",
                    [7] = "#,##0.00",
                    [8] = "#,##0.00",
                    [9] = "0"
                },
                ColumnAlignments: new Dictionary<int, ExcelTextAlign>
                {
                    [0] = ExcelTextAlign.Center,
                    [4] = ExcelTextAlign.Right,
                    [5] = ExcelTextAlign.Right,
                    [6] = ExcelTextAlign.Right,
                    [7] = ExcelTextAlign.Right,
                    [8] = ExcelTextAlign.Right,
                    [9] = ExcelTextAlign.Center
                }));

        var monthlyRows = new List<IReadOnlyList<object?>>();
        foreach (var p in data.List)
        {
            foreach (var m in p.Monthly)
            {
                monthlyRows.Add(
                [
                    p.PartnerName,
                    FormatOperatingEntityDisplay(p.OperatingEntityShortName, p.OperatingEntityName),
                    m.Month,
                    MoneyPrecision.RoundMoney(m.BusinessAmount),
                    MoneyPrecision.RoundMoney(m.InvoiceAmount),
                    MoneyPrecision.RoundMoney(m.DeltaAmount),
                    MoneyPrecision.RoundMoney(m.CumulativeGap),
                    m.UnpricedCount
                ]);
            }
        }

        var monthlySheet = new ExcelTableSheet(
            SheetName: "按月时间轴明细",
            TitleBanner: $"{title} · 按月时间轴明细",
            SubtitleBanner: subtitle,
            Headers:
            [
                partnerCol, "我方主体", "月份", "当月含税业务额", "当月有效发票额",
                "当月差额", "累计差额", "当月未定价项"
            ],
            Rows: monthlyRows,
            ColumnNumberFormats:
            [
                null, null, null, "#,##0.00", "#,##0.00", "#,##0.00", "#,##0.00", "0"
            ],
            ColumnAlignments:
            [
                ExcelTextAlign.Left, ExcelTextAlign.Center, ExcelTextAlign.Center, ExcelTextAlign.Right,
                ExcelTextAlign.Right, ExcelTextAlign.Right, ExcelTextAlign.Right, ExcelTextAlign.Center
            ]);

        return [summarySheet, monthlySheet];
    }
}
