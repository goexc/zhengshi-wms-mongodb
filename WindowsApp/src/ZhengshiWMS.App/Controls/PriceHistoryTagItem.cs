using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Controls;

/// <summary>
/// 单价输入框悬停历史单价列表中的单条标签数据模型（统一适配出库与入库）。
/// </summary>
public sealed class PriceHistoryTagItem
{
    public required decimal Price { get; init; }
    public required long Since { get; init; }
    public string PartnerId { get; init; } = string.Empty;
    public string PartnerName { get; init; } = string.Empty;
    public string SourceType { get; init; } = string.Empty;
    public string TaxMode { get; init; } = string.Empty;
    public string OrderCode { get; init; } = string.Empty;
    public bool CanDelete { get; init; }

    public bool IsQuote => string.Equals(SourceType, "material_quote", StringComparison.Ordinal);

    public string DisplayText
    {
        get
        {
            var prefix = SourceType switch
            {
                "material_quote" => "[报价定价] ",
                "customer_outbound" => "[历史出库] ",
                _ => string.Empty
            };
            var priceText = OutboundDomainHelper.FormatMoney3(Price);
            var partnerShort = OutboundDomainHelper.ShortenCustomerName(PartnerName);
            var partnerPart = string.IsNullOrWhiteSpace(partnerShort) ? string.Empty : $"({partnerShort})";
            var datePart = Since > 0 ? $"[{BeijingTime.FormatDate(Since)}]" : string.Empty;
            var taxPart = string.Equals(SourceType, "supplier_history", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(TaxMode)
                ? (string.Equals(TaxMode, TaxModes.Excluded, StringComparison.Ordinal) ? " 未税" : " 含税")
                : string.Empty;
            return $"{prefix}¥{priceText}{partnerPart}{datePart}{taxPart}".Trim();
        }
    }

    public string ToolTipText
    {
        get
        {
            var parts = new List<string> { $"点击采用单价 ¥{OutboundDomainHelper.FormatMoney3(Price)}" };
            if (!string.IsNullOrWhiteSpace(OrderCode))
            {
                parts.Add($"来源单号：{OrderCode}");
            }
            if (!string.IsNullOrWhiteSpace(PartnerName))
            {
                parts.Add($"往来单位：{PartnerName}");
            }
            if (Since > 0)
            {
                parts.Add($"生效时间：{BeijingTime.FormatDateTime(Since)}");
            }
            return string.Join("\r\n", parts);
        }
    }

    public static PriceHistoryTagItem FromMaterialPrice(MaterialPriceItem raw)
    {
        var isQuote = string.Equals(raw.SourceType, "material_quote", StringComparison.Ordinal);
        return new PriceHistoryTagItem
        {
            Price = raw.Price,
            Since = raw.Since,
            PartnerId = raw.CustomerId ?? string.Empty,
            PartnerName = raw.CustomerName ?? string.Empty,
            SourceType = raw.SourceType ?? string.Empty,
            CanDelete = !isQuote && !string.IsNullOrWhiteSpace(raw.CustomerId)
        };
    }

    public static PriceHistoryTagItem FromInboundPrice(InboundPriceHistoryItem raw)
    {
        var isQuote = string.Equals(raw.SourceType, "material_quote", StringComparison.Ordinal);
        return new PriceHistoryTagItem
        {
            Price = raw.Price,
            Since = raw.Since,
            PartnerId = raw.PartnerId ?? string.Empty,
            PartnerName = raw.PartnerName ?? string.Empty,
            SourceType = raw.SourceType ?? string.Empty,
            TaxMode = raw.TaxMode ?? string.Empty,
            OrderCode = raw.OrderCode ?? string.Empty,
            CanDelete = raw.CanDelete && !isQuote && !string.IsNullOrWhiteSpace(raw.PartnerId)
        };
    }
}

/// <summary>
/// 发起悬停历史单价浮层时的上下文请求。
/// </summary>
public sealed record PriceHistoryHoverRequest(
    string CacheKey,
    string Title,
    object LineContext,
    Func<CancellationToken, Task<IReadOnlyList<PriceHistoryTagItem>>> LoadAsync,
    Action<object, PriceHistoryTagItem> OnSelect,
    Func<object, PriceHistoryTagItem, Task<bool>>? OnDeleteAsync);
