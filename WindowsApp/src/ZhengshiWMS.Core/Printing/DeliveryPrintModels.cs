using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Printing;

public static class DeliveryPaperPresets
{
    public const string A5LandscapeA5R = "a5_landscape_a5r";
    public const string A5LandscapeRotated = "a5_landscape_rotated";
    public const string A5Portrait = "a5_portrait";
    public const string A4TwoUp = "a4_two_up";

    public const short WinDmOrientPortrait = 1;
    public const short WinDmOrientLandscape = 2;
    public const short WinDmPaperA4 = 9;
    public const short WinDmPaperA5 = 11;
    public const short WinDmPaperUser = 256;

    public static readonly IReadOnlyList<string> Order =
    [
        A5LandscapeA5R,
        A5LandscapeRotated,
        A5Portrait,
        A4TwoUp
    ];

    public static readonly IReadOnlyDictionary<string, DeliveryPaperSpec> Specs = new Dictionary<string, DeliveryPaperSpec>(StringComparer.Ordinal)
    {
        [A5LandscapeA5R] = new(
            A5LandscapeA5R,
            "A5 横向 · 横放进纸（A5R · 210×148mm · K200 推荐）",
            "A5 横向 · 横放 (A5R 210×148)",
            210, 148, 210, 148, 8, false,
            "适用纸盒横放 A5（宽 210mm 先进，如小米 K200 的 A5R）；程序会自动优先匹配驱动自带 210×148mm 纸型直出。"),
        [A5LandscapeRotated] = new(
            A5LandscapeRotated,
            "A5 横向 · 竖放进纸（A5 · 148×210mm 横向输出）",
            "A5 横向 · 竖放 (A5 148×210 横打)",
            210, 148, 210, 148, 8, false,
            "适用纸盒竖放 A5（窄 148mm 先进）；程序下发 A5 横向指令，如驱动强行返回纵向画布会自动旋转 90° 兜底不裁切。"),
        [A5Portrait] = new(
            A5Portrait,
            "A5 纵向（148×210mm）",
            "A5 纵向 (148×210)",
            148, 210, 148, 210, 16, false,
            "适用纸盒竖放 A5 纸并按竖版阅读打印。"),
        [A4TwoUp] = new(
            A4TwoUp,
            "A4 一页两联（上下双 A5 横向 + 裁切线）",
            "A4 一页两联 (210×297 对半裁开)",
            210, 148, 210, 297, 8, true,
            "使用 A4 纸盒免换纸，一张 A4 纸上下各打一联 A5 横向送货单，沿中间虚线裁开即可。")
    };

    public static string NormalizePreset(string? key)
        => !string.IsNullOrWhiteSpace(key) && Specs.ContainsKey(key.Trim()) ? key.Trim() : A5LandscapeA5R;

    public static int NormalizeCopies(int copies)
        => copies is 1 or 2 or 3 ? copies : 2;

    public static IReadOnlyList<string> CopyLabels(int copies) => NormalizeCopies(copies) switch
    {
        1 => ["无价联"],
        3 => ["第一联：仓库存根", "第二联：随货同行", "第三联：客户签收回执"],
        _ => ["第一联：仓库存根", "第二联：随货签收联"]
    };

    public static IReadOnlyList<string> CopyOptionLabels { get; } =
    [
        "1 联（无价联）",
        "2 联（仓库存根 + 随货签收联）",
        "3 联（仓库存根 + 随货同行 + 客户签收回执）"
    ];
}

public sealed record DeliveryPaperSpec(
    string Key,
    string Label,
    string ShortLabel,
    double ContentWidthMm,
    double ContentHeightMm,
    double PageWidthMm,
    double PageHeightMm,
    int RowsPerPage,
    bool TwoUpOnA4,
    string GuideText);

public sealed record DeliveryTableColumnSpec(string Key, string Title, int WidthPercent);

public static class DeliveryPrintLabels
{
    public const string OutboundDate = "出库日期";
    public const string ReceiptDate = "签收日期";
    public const string Sender = "发货人";
    public const string Deliverer = "送货人";
    public const string CustomerSign = "客户签收(盖章)";
}

public sealed record DeliverySignLayoutSpec(
    double RightColWidthMm,
    double ColumnGapMm,
    double YearBlankMinMm,
    double MonthDayBlankMinMm,
    double YearBlankWeight,
    double MonthDayBlankWeight);

public sealed record DeliveryDateBlankWidthsPx(
    int YearWidthPx,
    int MonthWidthPx,
    int DayWidthPx);

public static class DeliverySignLayout
{
    public const double PortraitWidthThresholdMm = 170.0;

    public static readonly DeliverySignLayoutSpec Landscape = new(
        RightColWidthMm: 80.0,
        ColumnGapMm: 10.0,
        YearBlankMinMm: 18.0,
        MonthDayBlankMinMm: 12.0,
        YearBlankWeight: 1.5,
        MonthDayBlankWeight: 1.0);

    public static readonly DeliverySignLayoutSpec Portrait = new(
        RightColWidthMm: 68.0,
        ColumnGapMm: 6.0,
        YearBlankMinMm: 16.0,
        MonthDayBlankMinMm: 11.0,
        YearBlankWeight: 1.5,
        MonthDayBlankWeight: 1.0);

    public static DeliverySignLayoutSpec ForPaper(DeliveryPaperSpec spec)
        => spec.ContentWidthMm < PortraitWidthThresholdMm ? Portrait : Landscape;

    public static DeliveryDateBlankWidthsPx ComputeDateBlankWidthsPx(int availableBlanksPx, DeliverySignLayoutSpec spec)
    {
        var safeTotal = Math.Max(3, availableBlanksPx);
        var totalWeight = spec.YearBlankWeight + spec.MonthDayBlankWeight * 2.0;
        var yearPx = Math.Max(1, (int)Math.Round(safeTotal * spec.YearBlankWeight / totalWeight));
        var monthPx = Math.Max(1, (int)Math.Round(safeTotal * spec.MonthDayBlankWeight / totalWeight));
        var dayPx = Math.Max(1, safeTotal - yearPx - monthPx);
        return new DeliveryDateBlankWidthsPx(yearPx, monthPx, dayPx);
    }
}

public static class DeliveryTableColumns
{
    public static readonly IReadOnlyList<DeliveryTableColumnSpec> Default =
    [
        new("index", "序号", 6),
        new("name", "物料名称", 16),
        new("model", "型号", 19),
        new("specification", "规格", 25),
        new("unit", "单位", 5),
        new("quantity", "发货数量", 10),
        new("actual_quantity", "实收(改)", 10),
        new("remark", "备注", 9)
    ];
}

public sealed record DeliverySheetPage(
    int CopyIndex,
    string CopyLabel,
    int PageNumber,
    int TotalPages,
    int StartIndex,
    IReadOnlyList<OutboundOrderMaterial> Items,
    bool IsLastPage);

public sealed record DeliveryPhysicalPage(
    DeliverySheetPage Top,
    DeliverySheetPage? Bottom,
    int PhysicalIndex,
    int PhysicalTotal)
{
    public string SummaryTitle
    {
        get
        {
            if (Bottom is not null)
            {
                return $"第 {PhysicalIndex} / {PhysicalTotal} 张 A4（上：{Top.CopyLabel} ｜ 下：{Bottom.CopyLabel}）";
            }
            if (Top.TotalPages > 1)
            {
                return $"第 {PhysicalIndex} / {PhysicalTotal} 页（{Top.CopyLabel} · 第 {Top.PageNumber}/{Top.TotalPages} 页）";
            }
            return $"第 {PhysicalIndex} / {PhysicalTotal} 页（{Top.CopyLabel}）";
        }
    }
}

public sealed record DeliveryPrintPlan(
    DeliveryPaperSpec Spec,
    int Copies,
    int TotalItems,
    decimal TotalQuantity,
    IReadOnlyList<DeliverySheetPage> LogicalSheets,
    IReadOnlyList<DeliveryPhysicalPage> PhysicalPages);

public sealed record DeliveryPrintDocument(
    OutboundOrderItem Order,
    IReadOnlyList<OutboundOrderMaterial> Materials,
    string CompanyName);

public static class DeliveryPrintTitleResolver
{
    /// <summary>
    /// 解析送货单打印抬头：优先取单据固化的经营主体全称快照，缺省依次回退主体简称与系统默认企业名称。
    /// </summary>
    public static string Resolve(OutboundOrderItem? order, string? fallbackCompanyName)
    {
        if (!string.IsNullOrWhiteSpace(order?.OperatingEntityName))
            return order.OperatingEntityName.Trim();
        if (!string.IsNullOrWhiteSpace(order?.OperatingEntityShortName))
            return order.OperatingEntityShortName.Trim();
        return fallbackCompanyName?.Trim() ?? string.Empty;
    }
}

public sealed record PrinterPaperForm(short Id, string Name, double WidthMm, double HeightMm);

public sealed record MatchedPaperConfig(
    short PaperSizeId,
    string PaperName,
    double CustomWidthMm,
    double CustomHeightMm,
    short Orientation,
    double TargetWidthMm,
    double TargetHeightMm,
    string MatchNote);

public static class DeliveryPrintPlanner
{
    public static long ResolveOutboundDateUnix(OutboundOrderItem? order)
    {
        if (order is null) return 0;
        return order.DepartureTime > 0 ? order.DepartureTime : order.CreatedAt;
    }

    public static DeliveryPrintPlan BuildPlan(IReadOnlyList<OutboundOrderMaterial>? materials, string? presetKey, int copies)
    {
        var list = materials ?? [];
        var key = DeliveryPaperPresets.NormalizePreset(presetKey);
        var spec = DeliveryPaperPresets.Specs[key];
        var safeCopies = DeliveryPaperPresets.NormalizeCopies(copies);
        var rowsPerPage = spec.RowsPerPage > 0 ? spec.RowsPerPage : 8;

        decimal totalQty = 0;
        foreach (var item in list)
        {
            totalQty += item.Quantity;
        }

        var pagesPerCopy = list.Count > 0 ? (list.Count + rowsPerPage - 1) / rowsPerPage : 1;
        var copyLabels = DeliveryPaperPresets.CopyLabels(safeCopies);
        var logical = new List<DeliverySheetPage>(copyLabels.Count * pagesPerCopy);

        for (var cIdx = 0; cIdx < copyLabels.Count; cIdx++)
        {
            var label = copyLabels[cIdx];
            if (list.Count == 0)
            {
                logical.Add(new DeliverySheetPage(cIdx, label, 1, 1, 1, [], true));
                continue;
            }
            for (var p = 0; p < pagesPerCopy; p++)
            {
                var start = p * rowsPerPage;
                var count = Math.Min(rowsPerPage, list.Count - start);
                var slice = list.Skip(start).Take(count).ToList();
                logical.Add(new DeliverySheetPage(cIdx, label, p + 1, pagesPerCopy, start + 1, slice, p == pagesPerCopy - 1));
            }
        }

        var physical = new List<DeliveryPhysicalPage>();
        if (spec.TwoUpOnA4)
        {
            var totalPhys = (logical.Count + 1) / 2;
            for (var i = 0; i < logical.Count; i += 2)
            {
                var bottom = i + 1 < logical.Count ? logical[i + 1] : null;
                physical.Add(new DeliveryPhysicalPage(logical[i], bottom, physical.Count + 1, totalPhys));
            }
        }
        else
        {
            for (var i = 0; i < logical.Count; i++)
            {
                physical.Add(new DeliveryPhysicalPage(logical[i], null, i + 1, logical.Count));
            }
        }

        return new DeliveryPrintPlan(spec, safeCopies, list.Count, totalQty, logical, physical);
    }

    public static MatchedPaperConfig MatchPrinterPaper(string? presetKey, IReadOnlyList<PrinterPaperForm>? forms)
    {
        var list = forms ?? [];
        var key = DeliveryPaperPresets.NormalizePreset(presetKey);
        var spec = DeliveryPaperPresets.Specs[key];

        switch (key)
        {
            case DeliveryPaperPresets.A5LandscapeA5R:
            {
                PrinterPaperForm? best210x148 = null;
                foreach (var f in list)
                {
                    if (NearPaperMm(f.WidthMm, 210) && NearPaperMm(f.HeightMm, 148))
                    {
                        if (IsRotatedA5FormName(f.Name))
                        {
                            return new MatchedPaperConfig(
                                f.Id, f.Name, 0, 0,
                                DeliveryPaperPresets.WinDmOrientPortrait, 210, 148,
                                $"已匹配驱动横放纸型 {f.Name} ({f.WidthMm:0}×{f.HeightMm:0}mm · 不旋转直出)");
                        }
                        best210x148 ??= f;
                    }
                }
                if (best210x148 is not null)
                {
                    var name = string.IsNullOrWhiteSpace(best210x148.Name) ? $"纸型#{best210x148.Id}" : best210x148.Name.Trim();
                    return new MatchedPaperConfig(
                        best210x148.Id, name, 0, 0,
                        DeliveryPaperPresets.WinDmOrientPortrait, 210, 148,
                        $"已匹配驱动 210×148mm 纸型 {name}（横放不旋转直出）");
                }

                foreach (var f in list)
                {
                    if (IsRotatedA5FormName(f.Name))
                    {
                        var orient = (f.WidthMm > 0 && f.HeightMm > 0 && f.WidthMm < f.HeightMm)
                            ? DeliveryPaperPresets.WinDmOrientLandscape
                            : DeliveryPaperPresets.WinDmOrientPortrait;
                        return new MatchedPaperConfig(
                            f.Id, f.Name, 0, 0, orient, 210, 148,
                            $"已匹配驱动纸型 {f.Name} (210×148mm)");
                    }
                }

                foreach (var f in list)
                {
                    if (IsStandardA5Form(f))
                    {
                        var name = string.IsNullOrWhiteSpace(f.Name) ? "A5" : f.Name.Trim();
                        return new MatchedPaperConfig(
                            f.Id, name, 0, 0, DeliveryPaperPresets.WinDmOrientLandscape, 210, 148,
                            $"驱动未提供 A5R，已回退为 {name} + 横向（若横放走纸错位，请改竖放纸张或点「打印机属性…」选自定义 210×148）");
                    }
                }

                return new MatchedPaperConfig(
                    DeliveryPaperPresets.WinDmPaperUser, "自定义 210×148mm", 210, 148,
                    DeliveryPaperPresets.WinDmOrientPortrait, 210, 148,
                    "未探测到 A5R/A5 纸型，尝试下发自定义 210×148mm（建议在「打印机属性…」中确认）");
            }

            case DeliveryPaperPresets.A5LandscapeRotated:
            {
                foreach (var f in list)
                {
                    if (IsStandardA5Form(f))
                    {
                        var name = string.IsNullOrWhiteSpace(f.Name) ? "A5" : f.Name.Trim();
                        return new MatchedPaperConfig(
                            f.Id, name, 0, 0, DeliveryPaperPresets.WinDmOrientLandscape, 210, 148,
                            $"已匹配驱动标准纸型 {name} + 横向（适配纸盒竖放 A5，148mm 窄边先进）");
                    }
                }
                return new MatchedPaperConfig(
                    DeliveryPaperPresets.WinDmPaperA5, "A5", 0, 0,
                    DeliveryPaperPresets.WinDmOrientLandscape, 210, 148,
                    "默认下发标准 A5 + 横向（适配纸盒竖放 A5）");
            }

            case DeliveryPaperPresets.A5Portrait:
            {
                foreach (var f in list)
                {
                    if (IsStandardA5Form(f))
                    {
                        var name = string.IsNullOrWhiteSpace(f.Name) ? "A5" : f.Name.Trim();
                        return new MatchedPaperConfig(
                            f.Id, name, 0, 0, DeliveryPaperPresets.WinDmOrientPortrait, 148, 210,
                            $"已匹配驱动纸型 {name} · 纵向 (148×210mm)");
                    }
                }
                return new MatchedPaperConfig(
                    DeliveryPaperPresets.WinDmPaperA5, "A5", 0, 0,
                    DeliveryPaperPresets.WinDmOrientPortrait, 148, 210,
                    "默认下发标准 A5 · 纵向 (148×210mm)");
            }

            default:
            {
                foreach (var f in list)
                {
                    if (f.Id == DeliveryPaperPresets.WinDmPaperA4 || (NearPaperMm(f.WidthMm, 210) && NearPaperMm(f.HeightMm, 297)))
                    {
                        var name = string.IsNullOrWhiteSpace(f.Name) ? "A4" : f.Name.Trim();
                        return new MatchedPaperConfig(
                            f.Id, name, 0, 0, DeliveryPaperPresets.WinDmOrientPortrait,
                            spec.PageWidthMm, spec.PageHeightMm,
                            $"已匹配驱动纸型 {name} · 纵向（210×297mm，上下两联对半裁开）");
                    }
                }
                return new MatchedPaperConfig(
                    DeliveryPaperPresets.WinDmPaperA4, "A4", 0, 0,
                    DeliveryPaperPresets.WinDmOrientPortrait, spec.PageWidthMm, spec.PageHeightMm,
                    "默认下发 A4 · 纵向（上下两联对半裁开）");
            }
        }
    }

    private static bool NearPaperMm(double actual, double expected)
        => Math.Abs(actual - expected) <= 3.5;

    private static bool IsRotatedA5FormName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }
        var trimmed = name.Trim();
        var upper = trimmed.ToUpperInvariant();
        if (upper.Contains("A5R", StringComparison.Ordinal)
            || upper.Contains("A5-R", StringComparison.Ordinal)
            || upper.Contains("A5(R)", StringComparison.Ordinal)
            || upper.Contains("A5 (R)", StringComparison.Ordinal))
        {
            return true;
        }
        return upper.Contains("A5", StringComparison.Ordinal)
               && (upper.Contains("ROTATED", StringComparison.Ordinal)
                   || upper.Contains("LANDSCAPE", StringComparison.Ordinal)
                   || upper.Contains("LEF", StringComparison.Ordinal)
                   || trimmed.Contains("旋转", StringComparison.Ordinal)
                   || trimmed.Contains("横", StringComparison.Ordinal));
    }

    private static bool IsStandardA5Form(PrinterPaperForm form)
    {
        if (IsRotatedA5FormName(form.Name))
        {
            return false;
        }
        if (form.Id == DeliveryPaperPresets.WinDmPaperA5)
        {
            return true;
        }
        var upper = (form.Name ?? string.Empty).Trim().ToUpperInvariant();
        return NearPaperMm(form.WidthMm, 148)
               && NearPaperMm(form.HeightMm, 210)
               && (string.IsNullOrEmpty(upper) || upper.Contains("A5", StringComparison.Ordinal));
    }
}
