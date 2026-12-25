using System.Globalization;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Services;

public sealed record MaterialQuoteCategoryDef(
    string Code,
    string Name,
    int SortRank,
    IReadOnlyList<string> DefaultItemNames);

public sealed record MaterialQuoteCalcSummary(
    decimal TotalCost,
    decimal ProfitAmount,
    decimal ProfitRate,
    decimal TaxRate,
    decimal TaxAmount,
    decimal BaseWithoutTax,
    decimal ComputedFinalPrice,
    decimal EffectiveFinalPrice);

/// <summary>
/// Phase 5 纯托管业务计算与校验引擎：
/// 覆盖客户新料报价 9 分组 26 默认成本项、销售利润率与税额测算、
/// 物料/计划提交前校验及图片缩略图 URL 拼装。
/// </summary>
public static class MaterialQuoteCalculator
{
    // 与后端 api/internal/logic/material/quote/export.go:264 roundMoney(4) 保持一致，避免保存时截断 4 位小数成本项
    public const int MoneyDecimals = 4;
    public const int RateDecimals = 5;

    private static readonly string[] PartnerNameNoiseTokens =
    [
        "有限责任公司", "股份有限公司", "有限公司", "股份", "科技", "机械", "制造",
        "部件", "汽车", "农业", "装备", "工贸", "山东省", "山东", "潍坊市", "潍坊", "诸城市", "诸城"
    ];

    public static readonly IReadOnlyList<MaterialQuoteCategoryDef> Categories =
    [
        new("material", "材料成本", 10, ["原材料", "辅料", "材料损耗"]),
        new("process", "加工工序成本", 20, ["下料", "折弯", "焊接", "机加工", "表面处理"]),
        new("labor_equipment", "人工/设备成本", 30, ["人工工时", "设备工时", "调机费"]),
        new("quality", "质量成本", 40, ["检验", "返工预估"]),
        new("packing_logistics", "包装/物流成本", 50, ["清点", "标签", "打包", "纸箱", "运费", "装卸费"]),
        new("management", "管理成本", 70, ["管理费", "财务成本"]),
        new("tooling", "模具/治具摊销", 80, ["模具摊销", "治具摊销"]),
        new("loss", "损耗成本", 90, ["生产损耗", "异常损耗"]),
        new("other", "其他成本", 110, ["其他"]),
    ];

    private static readonly Dictionary<string, MaterialQuoteCategoryDef> CategoryMap =
        Categories.ToDictionary(c => c.Code, StringComparer.Ordinal);

    public static string NormalizeCategoryCode(string? code)
    {
        var trimmed = (code ?? string.Empty).Trim();
        if (string.Equals(trimmed, "packing", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "freight", StringComparison.OrdinalIgnoreCase))
        {
            return "packing_logistics";
        }
        return CategoryMap.ContainsKey(trimmed) ? trimmed : "other";
    }

    public static MaterialQuoteCategoryDef GetCategoryDef(string? code)
        => CategoryMap[NormalizeCategoryCode(code)];

    /// <summary>
    /// 生成新建报价单时的 26 个默认成本项：仅材料成本第一项「原材料」默认启用。
    /// </summary>
    public static List<MaterialQuoteCostItem> BuildDefaultCostItems()
    {
        var list = new List<MaterialQuoteCostItem>(26);
        foreach (var cat in Categories)
        {
            for (var i = 0; i < cat.DefaultItemNames.Count; i++)
            {
                var itemName = cat.DefaultItemNames[i];
                list.Add(new MaterialQuoteCostItem
                {
                    Index = i + 1,
                    CategoryCode = cat.Code,
                    CategoryName = cat.Name,
                    Name = itemName,
                    Enabled = cat.Code == "material" && i == 0,
                    Custom = false,
                    Amount = 0m,
                    Remark = string.Empty
                });
            }
        }
        return list;
    }

    /// <summary>
    /// 将服务端加载或编辑态的成本项按 9 分组固定顺序规整并重排组内 1..N 序号。
    /// 若传入列表为空则返回标准 26 默认项。
    /// </summary>
    public static List<MaterialQuoteCostItem> NormalizeCostItems(IEnumerable<MaterialQuoteCostItem>? source)
    {
        var raw = source?.ToList() ?? [];
        if (raw.Count == 0)
        {
            return BuildDefaultCostItems();
        }

        var grouped = new Dictionary<string, List<MaterialQuoteCostItem>>(StringComparer.Ordinal);
        foreach (var cat in Categories)
        {
            grouped[cat.Code] = [];
        }

        foreach (var item in raw)
        {
            var cat = GetCategoryDef(item.CategoryCode);
            grouped[cat.Code].Add(new MaterialQuoteCostItem
            {
                Index = item.Index,
                CategoryCode = cat.Code,
                CategoryName = string.IsNullOrWhiteSpace(item.CategoryName) ? cat.Name : item.CategoryName.Trim(),
                Name = item.Name?.Trim() ?? string.Empty,
                Enabled = item.Enabled,
                Custom = item.Custom,
                Amount = item.Amount < 0m ? 0m : RoundMoney(item.Amount),
                Remark = item.Remark?.Trim() ?? string.Empty
            });
        }

        var result = new List<MaterialQuoteCostItem>(raw.Count);
        foreach (var cat in Categories)
        {
            var bucket = grouped[cat.Code];
            bucket.Sort((a, b) => a.Index.CompareTo(b.Index));
            for (var i = 0; i < bucket.Count; i++)
            {
                bucket[i].Index = i + 1;
                bucket[i].CategoryCode = cat.Code;
                bucket[i].CategoryName = cat.Name;
                result.Add(bucket[i]);
            }
        }
        return result;
    }

    public static decimal RoundMoney(decimal value, int decimals = MoneyDecimals)
        => Math.Round(value, decimals, MidpointRounding.AwayFromZero);

    public static decimal RoundRate(decimal fraction)
        => Math.Round(fraction, RateDecimals, MidpointRounding.AwayFromZero);

    public static decimal PercentToFraction(decimal percent)
        => percent <= 0m ? 0m : RoundRate(percent / 100m);

    public static decimal FractionToPercent(decimal fraction)
        => fraction <= 0m ? 0m : RoundMoney(fraction * 100m);

    /// <summary>
    /// 兼容历史只存了 profit_rate 未存 profit_amount 的旧报价单，反推初始利润金额。
    /// </summary>
    public static decimal ResolveInitialProfitAmount(decimal totalCost, decimal profitAmount, decimal profitRate)
    {
        if (profitAmount > 0m) return RoundMoney(profitAmount);
        if (totalCost > 0m && profitRate > 0m && profitRate < 1m)
        {
            return RoundMoney(totalCost * profitRate / (1m - profitRate));
        }
        return 0m;
    }

    /// <summary>
    /// 详细模式或简单模式报价实时测算（与 web quoteCalculator.ts 及后端 quote 逻辑一致）。
    /// 利润率为销售利润率：profitAmount / (totalCost + profitAmount)。
    /// </summary>
    public static MaterialQuoteCalcSummary Calculate(
        string quoteMode,
        IEnumerable<MaterialQuoteCostItem>? costItems,
        decimal simplePrice,
        decimal profitAmount,
        decimal taxRateFraction,
        decimal manualFinalPrice)
    {
        var safeTaxRate = taxRateFraction < 0m ? 0m : RoundRate(taxRateFraction);
        var safeManualFinal = manualFinalPrice < 0m ? 0m : RoundMoney(manualFinalPrice);

        if (string.Equals(quoteMode?.Trim(), MaterialQuoteModes.Simple, StringComparison.Ordinal))
        {
            var safeSimple = simplePrice < 0m ? 0m : RoundMoney(simplePrice);
            var rawTax = safeSimple * safeTaxRate;
            var tax = RoundMoney(rawTax);
            var computed = RoundMoney(safeSimple + rawTax);
            var effective = safeManualFinal > 0m ? safeManualFinal : computed;
            return new MaterialQuoteCalcSummary(
                TotalCost: 0m,
                ProfitAmount: 0m,
                ProfitRate: 0m,
                TaxRate: safeTaxRate,
                TaxAmount: tax,
                BaseWithoutTax: safeSimple,
                ComputedFinalPrice: computed,
                EffectiveFinalPrice: effective);
        }

        var totalCost = RoundMoney(
            (costItems ?? [])
            .Where(x => x.Enabled && x.Amount > 0m)
            .Sum(x => x.Amount));
        var safeProfit = profitAmount < 0m ? 0m : RoundMoney(profitAmount);
        var baseWithoutTax = RoundMoney(totalCost + safeProfit);
        var profitRate = baseWithoutTax > 0m ? RoundRate(safeProfit / baseWithoutTax) : 0m;
        var rawTaxAmount = baseWithoutTax * safeTaxRate;
        var taxAmount = RoundMoney(rawTaxAmount);
        var computedFinal = RoundMoney(baseWithoutTax + rawTaxAmount);
        var effectiveFinal = safeManualFinal > 0m ? safeManualFinal : computedFinal;

        return new MaterialQuoteCalcSummary(
            TotalCost: totalCost,
            ProfitAmount: safeProfit,
            ProfitRate: profitRate,
            TaxRate: safeTaxRate,
            TaxAmount: taxAmount,
            BaseWithoutTax: baseWithoutTax,
            ComputedFinalPrice: computedFinal,
            EffectiveFinalPrice: effectiveFinal);
    }

    public static string? ValidateQuoteSave(MaterialQuoteSaveRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.DeliveryId))
        {
            return "缺少来源首次交付记录";
        }
        if (req.TaxRate < 0m)
        {
            return "税率不能小于 0";
        }
        if (req.FinalPrice < 0m)
        {
            return "最终报价单价不能小于 0";
        }
        if (req.ValidFrom > 0 && req.ValidTo > 0 && req.ValidTo < req.ValidFrom)
        {
            return "报价有效结束时间不能早于开始时间";
        }

        if (string.Equals(req.QuoteMode, MaterialQuoteModes.Simple, StringComparison.Ordinal))
        {
            if (req.SimplePrice <= 0m)
            {
                return "简单报价单价必须大于 0";
            }
            return null;
        }

        if (req.ProfitAmount < 0m)
        {
            return "利润金额不能小于 0";
        }

        var enabledItems = (req.CostItems ?? []).Where(x => x.Enabled).ToList();
        foreach (var item in enabledItems)
        {
            if (string.IsNullOrWhiteSpace(item.Name))
            {
                return $"「{item.CategoryName}」中存在已启用但未填写名称的成本项";
            }
            if (item.Amount < 0m)
            {
                return $"成本项「{item.Name}」金额不能为负数";
            }
        }

        var hasPositiveCost = enabledItems.Any(x => x.Amount > 0m);
        if (!hasPositiveCost && req.FinalPrice <= 0m)
        {
            return "详细报价请至少启用并填写 1 项大于 0 的成本金额，或填写最终报价单价";
        }
        return null;
    }

    public static string? ValidateMaterialSave(MaterialSaveRequest req, bool isCreate)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
        {
            return "请输入物料名称";
        }
        if (string.IsNullOrWhiteSpace(req.Model))
        {
            return "请输入物料型号";
        }
        if (string.IsNullOrWhiteSpace(req.Specification))
        {
            return "请输入物料规格";
        }
        if (req.Quantity < 0m)
        {
            return "安全库存不能小于 0";
        }
        if (!string.IsNullOrEmpty(req.Remark) && req.Remark.Trim().Length > 125)
        {
            return "备注不能超过 125 个字符";
        }
        if (isCreate && req.Price is < 0m)
        {
            return "初始单价不能小于 0";
        }
        return null;
    }

    public static string? ValidatePlanAdd(PlanAddRequest req)
    {
        if (!PlanTypes.All.Contains(req.Type))
        {
            return "请选择计划类型（采购计划或生产计划）";
        }
        if (string.Equals(req.Type, PlanTypes.Purchase, StringComparison.Ordinal) && string.IsNullOrWhiteSpace(req.SupplierId))
        {
            return "采购计划必须选择关联供应商";
        }
        if (string.Equals(req.Type, PlanTypes.Production, StringComparison.Ordinal) && string.IsNullOrWhiteSpace(req.CustomerId))
        {
            return "生产计划必须选择关联客户";
        }
        if (string.IsNullOrWhiteSpace(req.MaterialId))
        {
            return "请选择计划物料";
        }
        if (req.MaterialQuantity <= 0m)
        {
            return "计划数量必须大于 0";
        }
        if (!BeijingTime.TryParseDate(req.Deadline, out _))
        {
            return "截止日期格式必须为 YYYY-MM-DD";
        }
        return null;
    }

    public static string? ValidatePlanUpdate(PlanUpdateRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Id))
        {
            return "缺少计划 ID";
        }
        if (req.MaterialQuantity <= 0m)
        {
            return "计划数量必须大于 0";
        }
        if (!BeijingTime.TryParseDate(req.Deadline, out _))
        {
            return "截止日期格式必须为 YYYY-MM-DD";
        }
        return null;
    }

    public static string ShortenPartnerName(string? name)
    {
        var text = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text)) return string.Empty;
        foreach (var token in PartnerNameNoiseTokens)
        {
            text = text.Replace(token, string.Empty, StringComparison.Ordinal);
        }
        text = text.Trim();
        return string.IsNullOrEmpty(text) ? (name ?? string.Empty).Trim() : text;
    }

    /// <summary>
    /// 拼装 COS 图片访问 URL；对非 .svg 相对对象键可追加数据万象缩略图后缀（如 _148x148 / _296x148 / _1024x1024）。
    /// </summary>
    public static string BuildImageUrl(string imageBaseUrl, string? reference, string? thumbSuffix = null)
    {
        var key = (reference ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(key)) return string.Empty;

        var full = Api.WmsHttpTransport.ResolveAssetUrl(imageBaseUrl, key);
        if (string.IsNullOrWhiteSpace(thumbSuffix)
            || key.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return full;
        }
        return full + thumbSuffix.Trim();
    }

    public static string FormatPrice3(decimal price)
        => price.ToString("N3", CultureInfo.InvariantCulture);

    public static string FormatPlain3(decimal value)
        => value.ToString("0.000", CultureInfo.InvariantCulture);
}
