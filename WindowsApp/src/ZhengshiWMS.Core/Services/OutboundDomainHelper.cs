using System.Globalization;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Services;

/// <summary>
/// 出库领域纯逻辑工具集：严格对齐 Web 端出库单管理、核价、调价、报表中的业务判定与格式化规则。
/// </summary>
public static class OutboundDomainHelper
{
    private static readonly string[] NameMaskTokens =
    [
        "有限责任公司", "有限公司", "股份",
        "科技", "机械", "制造", "部件", "汽车", "农业", "装备", "工贸",
        "山东省", "山东", "潍坊市", "潍坊", "诸城市", "诸城"
    ];

    public static bool IsReceivableType(string? orderType)
        => string.Equals(orderType?.Trim(), OutboundTypes.Sale, StringComparison.Ordinal)
           || string.Equals(orderType?.Trim(), OutboundTypes.Sample, StringComparison.Ordinal);

    public static bool HasUnpricedMaterial(OutboundOrderItem? order)
    {
        if (order is null || !IsReceivableType(order.Type))
        {
            return false;
        }
        if (order.Materials is { Count: > 0 })
        {
            return order.Materials.Any(m => m.Price <= 0m);
        }
        return order.UnpricedLineCount > 0;
    }

    public static int GetUnpricedCount(OutboundOrderItem? order)
    {
        if (order is null || !IsReceivableType(order.Type))
        {
            return 0;
        }
        if (order.UnpricedLineCount > 0)
        {
            return order.UnpricedLineCount;
        }
        return order.Materials?.Count(m => m.Price <= 0m) ?? 0;
    }

    public static List<OutboundOrderMaterial> SortedMaterials(OutboundOrderItem? order)
    {
        if (order?.Materials is not { Count: > 0 }) return [];
        return order.Materials.OrderBy(m => m.Index).ToList();
    }

    public static decimal SumQuantity(IEnumerable<OutboundOrderMaterial>? materials)
        => materials is null ? 0m : materials.Sum(m => m.Quantity);

    /// <summary>
    /// 对比现场签收数量与原始开单快照数量（对齐 web/src/views/outbound/receipt/index.vue originalDispatchQty）：
    /// 返回 null 表示未变更或无快照；返回 -1 表示现场新增；返回正数表示原始发货数量。
    /// </summary>
    public static decimal? GetOriginalDispatchQty(OutboundOrderItem? order, OutboundOrderMaterial? row)
    {
        if (order is null || row is null || !order.DeliveryChanged || order.DispatchMaterials is not { Count: > 0 })
        {
            return null;
        }
        var snap = order.DispatchMaterials.FirstOrDefault(s =>
            !string.IsNullOrWhiteSpace(row.MaterialId) &&
            string.Equals(s.MaterialId, row.MaterialId, StringComparison.Ordinal));
        if (snap is null)
        {
            return -1m;
        }
        return snap.Quantity != row.Quantity ? snap.Quantity : null;
    }

    public static (string Text, string Tone) GetStampInfo(OutboundOrderItem? order)
    {
        if (order is null) return ("已出库·待签收", "pending");
        if (string.Equals(order.Status, OutboundStatuses.Signed, StringComparison.Ordinal))
        {
            if (string.Equals(order.FinanceStatus, "pending_review", StringComparison.Ordinal) || HasUnpricedMaterial(order))
            {
                return ("待财务核价", "review");
            }
            return ("已签收·已核验", "verified");
        }
        if (!string.IsNullOrWhiteSpace(order.RejectReason))
        {
            return ("财务退回重签", "rejected");
        }
        return ("已出库·待签收", "pending");
    }

    public static string GetSignedSubStatusText(OutboundOrderItem? order)
    {
        if (order is null || !string.Equals(order.Status, OutboundStatuses.Signed, StringComparison.Ordinal))
        {
            return string.Empty;
        }
        if (string.Equals(order.FinanceStatus, "pending_review", StringComparison.Ordinal))
        {
            return "（待财务核价）";
        }
        if (HasUnpricedMaterial(order))
        {
            return "（含未定价项）";
        }
        return "（财务已核验）";
    }

    public static string FormatUnitPrice(decimal value)
    {
        var normalized = value == 0m ? 0m : value;
        var raw = normalized.ToString("0.######", CultureInfo.InvariantCulture);
        var dot = raw.IndexOf('.');
        if (dot >= 0 && raw.Length - dot - 1 > 3)
        {
            return raw;
        }
        return normalized.ToString("0.000", CultureInfo.InvariantCulture);
    }

    public static bool NeedsFinanceApprove(OutboundOrderItem? order)
    {
        if (order is null || !string.Equals(order.Status, OutboundStatuses.Signed, StringComparison.Ordinal))
        {
            return false;
        }
        return string.Equals(order.FinanceStatus, "pending_review", StringComparison.Ordinal)
               || HasUnpricedMaterial(order);
    }

    public static string LockFlagLabel(string? flag) => (flag ?? string.Empty).Trim() switch
    {
        "reconciled" => "已对账",
        "invoiced" => "已开票",
        "paid" => "已回款",
        var other => other
    };

    public static string FormatLockFlagsSummary(IReadOnlyList<string>? flags)
    {
        if (flags is null || flags.Count == 0) return string.Empty;
        return string.Join(" · ", flags.Select(LockFlagLabel).Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    public static string PriceSourceLabel(string? sourceType) => (sourceType ?? string.Empty).Trim() switch
    {
        "material_quote" => "报价单",
        "outbound" => "历史成交",
        "manual" => "手工维护",
        _ => "参考价"
    };

    /// <summary>
    /// 1:1 复刻 web/src/utils/name_encrypt.ts，用于历史价标签中缩短客户名称显示。
    /// </summary>
    public static string ShortenCustomerName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }
        var result = name;
        foreach (var token in NameMaskTokens)
        {
            result = result.Replace(token, string.Empty, StringComparison.Ordinal);
        }
        return result;
    }

    public static List<MaterialPriceItem> SortPricesForDisplay(IEnumerable<MaterialPriceItem>? prices)
    {
        if (prices is null) return [];
        return prices
            .Where(p => p.SourceValid)
            .OrderByDescending(p => p.Since)
            .ThenBy(p => string.Equals(p.SourceType, "material_quote", StringComparison.Ordinal) ? 0 : 1)
            .ToList();
    }

    public static MaterialPriceItem? PickBestQuotePrice(IEnumerable<MaterialPriceItem>? prices)
    {
        if (prices is null) return null;
        var validPositive = prices
            .Where(p => p.SourceValid && p.Price > 0m)
            .ToList();
        var bestQuote = validPositive
            .Where(p => string.Equals(p.SourceType, "material_quote", StringComparison.Ordinal))
            .OrderByDescending(p => p.Since)
            .FirstOrDefault();
        if (bestQuote is not null)
        {
            return bestQuote;
        }
        return validPositive
            .OrderByDescending(p => p.Since)
            .FirstOrDefault();
    }

    /// <summary>
    /// 计算当前价格相对参考价的偏离百分比（四舍五入取整）；无有效参考价或当前价 <= 0 返回 null。
    /// </summary>
    public static int? CalculatePriceDiffPercent(decimal currentPrice, MaterialLatestPriceItem? reference)
    {
        if (reference is null || !reference.HasPrice || reference.Price <= 0m || currentPrice <= 0m)
        {
            return null;
        }
        var pct = ((currentPrice - reference.Price) / reference.Price) * 100m;
        return (int)Math.Round(pct, 0, MidpointRounding.AwayFromZero);
    }

    public static bool IsQuantityAnomaly(decimal? quantity, MaterialLatestPriceItem? reference)
    {
        if (quantity is null || reference is null || reference.AvgQuantity <= 0m)
        {
            return false;
        }
        return quantity.Value > reference.AvgQuantity * 5m;
    }

    public static string FormatQty(decimal value)
        => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string FormatMoney3(decimal value)
    {
        var rounded = Math.Round(value, 3, MidpointRounding.AwayFromZero);
        if (rounded == 0m) rounded = 0m;
        return rounded.ToString("#,##0.000", CultureInfo.InvariantCulture);
    }

    public static string FormatPrecisionMoney(decimal value)
    {
        var r4 = Math.Round(value, 4, MidpointRounding.AwayFromZero);
        var r3 = Math.Round(value, 3, MidpointRounding.AwayFromZero);
        if (Math.Abs(r4 - r3) > 0.000000001m)
        {
            return r4.ToString("#,##0.0000", CultureInfo.InvariantCulture);
        }
        if (r3 == 0m) r3 = 0m;
        return r3.ToString("#,##0.000", CultureInfo.InvariantCulture);
    }
}
