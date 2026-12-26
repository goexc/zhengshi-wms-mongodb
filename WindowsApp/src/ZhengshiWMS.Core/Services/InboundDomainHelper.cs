using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Services;

/// <summary>
/// 入库领域纯逻辑工具集：严格对齐 web/src/views/inbound/receipt/index.vue 及 enums/inbound.ts。
/// </summary>
public static class InboundDomainHelper
{
    public static bool IsPendingFinance(InboundReceiptItem? receipt)
        => receipt is not null && string.Equals(receipt.FinanceStatus, InboundFinanceStatuses.PendingReview, StringComparison.Ordinal);

    public static bool IsLocked(InboundReceiptItem? receipt)
        => receipt is { LockFlags.Count: > 0 };

    public static bool IsLegacyProduction(InboundReceiptItem? receipt)
        => receipt is not null && InboundTypes.IsLegacyProduction(receipt.Type);

    public static bool IsReturnType(string? inboundType)
        => InboundTypes.IsReturn(inboundType);

    public static bool HasUnpricedMaterial(InboundReceiptItem? receipt)
    {
        if (receipt is null || IsPendingFinance(receipt) || IsLegacyProduction(receipt))
        {
            return false;
        }
        if (receipt.Materials is { Count: > 0 })
        {
            return receipt.Materials.Any(m => m.Price <= 0m);
        }
        return receipt.UnpricedLineCount > 0;
    }

    public static int GetUnpricedCount(InboundReceiptItem? receipt)
    {
        if (receipt is null) return 0;
        if (receipt.UnpricedLineCount > 0) return receipt.UnpricedLineCount;
        return receipt.Materials?.Count(m => m.Price <= 0m) ?? 0;
    }

    public static string LedgerStatusLabel(string? status) => (status ?? string.Empty).Trim() switch
    {
        "pending" => "待入账",
        "posted" => "已入账",
        "adjusted" => "已调差",
        "not_applicable" => "不计账",
        _ => string.IsNullOrWhiteSpace(status) ? "—" : status
    };

    public static string FinanceStatusLabel(string? status) => (status ?? string.Empty).Trim() switch
    {
        InboundFinanceStatuses.PendingReview => "待财务核价",
        InboundFinanceStatuses.Approved => "已核验入账",
        _ => string.IsNullOrWhiteSpace(status) ? "已核验入账" : status
    };

    public static string StatusBadgeText(InboundReceiptItem receipt, bool canViewPrice)
        => GetStampInfo(receipt, canViewPrice).Text;

    public static (string Text, string Tone) GetStampInfo(InboundReceiptItem? receipt, bool canViewPrice)
    {
        if (receipt is null) return ("待财务核价", "pending");
        if (!string.IsNullOrWhiteSpace(receipt.RejectReason))
        {
            return ("已退回待改", "rejected");
        }
        if (IsPendingFinance(receipt))
        {
            return ("待财务核价", "pending");
        }
        if (canViewPrice && HasUnpricedMaterial(receipt))
        {
            return ("已核验·待补价", "review");
        }
        return ("已核验入账", "verified");
    }

    public static string GetPartnerLabel(InboundReceiptItem? receipt)
        => receipt is not null && IsReturnType(receipt.Type) ? "退货客户：" : "供货单位（供应商）：";

    public static string GetVoucherSubtitle(InboundReceiptItem? receipt, bool canViewPrice)
    {
        if (receipt is not null && IsReturnType(receipt.Type))
        {
            return canViewPrice ? "客户退货凭证 · 财务核验联" : "客户退货凭证 · 仓库验收联";
        }
        return canViewPrice ? "收货入库凭证 · 财务核验联" : "仓库收货凭证 · 无价验收联";
    }

    public static string GetLedgerTone(string? status) => (status ?? string.Empty).Trim() switch
    {
        "posted" or "adjusted" => "green",
        "pending" => "amber",
        _ => "muted"
    };

    public static decimal SumQuantity(IEnumerable<InboundMaterialItem>? materials)
        => materials is null ? 0m : materials.Sum(m => m.EffectiveQuantity);

    public static List<InboundMaterialItem> SortedMaterials(InboundReceiptItem? receipt)
    {
        if (receipt?.Materials is not { Count: > 0 }) return [];
        return receipt.Materials.OrderBy(m => m.Index).ToList();
    }

    public static string BuildProgressSummary(InboundReceiptItem receipt, bool canViewPrice)
    {
        var tags = new List<string>();
        if (!string.IsNullOrWhiteSpace(receipt.RejectReason))
        {
            tags.Add($"退回：{receipt.RejectReason}");
        }
        if (canViewPrice && HasUnpricedMaterial(receipt))
        {
            tags.Add($"未定价 {GetUnpricedCount(receipt)} 项");
        }
        if (canViewPrice && !string.IsNullOrWhiteSpace(receipt.LedgerStatus))
        {
            tags.Add($"账务:{LedgerStatusLabel(receipt.LedgerStatus)}");
        }
        if (receipt.HasLegacyRecords)
        {
            tags.Add("历史分批旧单");
        }
        var locks = OutboundDomainHelper.FormatLockFlagsSummary(receipt.LockFlags);
        if (!string.IsNullOrEmpty(locks))
        {
            tags.Add($"锁:{locks}");
        }
        return tags.Count > 0 ? string.Join(" · ", tags) : FinanceStatusLabel(receipt.FinanceStatus);
    }

    public static string FormatTotalQuantitySummary(IEnumerable<(string Unit, decimal Quantity)> items)
    {
        var list = items.ToList();
        if (list.Count == 0) return "共 0 种货物";

        var units = list
            .Select(x => (x.Unit ?? string.Empty).Trim())
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (units.Count == 1)
        {
            var sum = list.Sum(x => x.Quantity);
            return $"合计 {OutboundDomainHelper.FormatQty(sum)} {units[0]}";
        }
        return $"共 {list.Count} 种货物";
    }
}
