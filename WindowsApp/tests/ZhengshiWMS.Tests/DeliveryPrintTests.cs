using Xunit;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Infrastructure.Printing;

namespace ZhengshiWMS.Tests;

public sealed class DeliveryPrintTests
{
    [Fact]
    public void BuildDeliveryPrintPlanHandlesPaginationAndCopiesAccurately()
    {
        var emptyPlan = DeliveryPrintPlanner.BuildPlan(null, DeliveryPaperPresets.A5LandscapeA5R, 2);
        Assert.Equal(2, emptyPlan.PhysicalPages.Count);
        Assert.Equal("第一联：仓库存根", emptyPlan.PhysicalPages[0].Top.CopyLabel);
        Assert.Equal("第二联：随货签收联", emptyPlan.PhysicalPages[1].Top.CopyLabel);

        var items = Enumerable.Range(1, 19)
            .Select(i => new OutboundOrderMaterial
            {
                Index = i,
                Name = $"物料{i}",
                Model = $"M{i}",
                Specification = "304",
                Unit = "个",
                Quantity = 1.5m
            })
            .ToList();

        // A5 横向每页 8 行：19 项 -> 3 页/联 × 2 联 = 6 页
        var a5Plan = DeliveryPrintPlanner.BuildPlan(items, DeliveryPaperPresets.A5LandscapeA5R, 2);
        Assert.Equal(6, a5Plan.PhysicalPages.Count);
        Assert.Equal(1, a5Plan.PhysicalPages[0].Top.StartIndex);
        Assert.Equal(8, a5Plan.PhysicalPages[0].Top.Items.Count);
        Assert.False(a5Plan.PhysicalPages[0].Top.IsLastPage);
        Assert.Equal(17, a5Plan.PhysicalPages[2].Top.StartIndex);
        Assert.Equal(3, a5Plan.PhysicalPages[2].Top.Items.Count);
        Assert.True(a5Plan.PhysicalPages[2].Top.IsLastPage);
        Assert.Equal(28.5m, a5Plan.TotalQuantity);

        // A4 一页两联：6 个逻辑页 -> 3 张物理 A4 纸
        var a4Plan = DeliveryPrintPlanner.BuildPlan(items, DeliveryPaperPresets.A4TwoUp, 2);
        Assert.Equal(3, a4Plan.PhysicalPages.Count);
        Assert.NotNull(a4Plan.PhysicalPages[0].Bottom);

        // A5 纵向每页 16 行：19 项 -> 2 页/联 × 3 联 = 6 页
        var portPlan = DeliveryPrintPlanner.BuildPlan(items, DeliveryPaperPresets.A5Portrait, 3);
        Assert.Equal(6, portPlan.PhysicalPages.Count);
        Assert.Equal("第三联：客户签收回执", portPlan.PhysicalPages[5].Top.CopyLabel);
    }

    [Fact]
    public void MatchPrinterPaperForXiaomiK200AndFallbacks()
    {
        var k200Forms = new List<PrinterPaperForm>
        {
            new(DeliveryPaperPresets.WinDmPaperA4, "A4", 210, 297),
            new(DeliveryPaperPresets.WinDmPaperA5, "A5", 148, 210),
            new(142, "A5R", 210, 148)
        };

        var a5r = DeliveryPrintPlanner.MatchPrinterPaper(DeliveryPaperPresets.A5LandscapeA5R, k200Forms);
        Assert.Equal(142, a5r.PaperSizeId);
        Assert.Equal(DeliveryPaperPresets.WinDmOrientPortrait, a5r.Orientation);
        Assert.Contains("A5R", a5r.MatchNote);

        var a5Vert = DeliveryPrintPlanner.MatchPrinterPaper(DeliveryPaperPresets.A5LandscapeRotated, k200Forms);
        Assert.Equal(DeliveryPaperPresets.WinDmPaperA5, a5Vert.PaperSizeId);
        Assert.Equal(DeliveryPaperPresets.WinDmOrientLandscape, a5Vert.Orientation);

        var a5Port = DeliveryPrintPlanner.MatchPrinterPaper(DeliveryPaperPresets.A5Portrait, k200Forms);
        Assert.Equal(DeliveryPaperPresets.WinDmPaperA5, a5Port.PaperSizeId);
        Assert.Equal(DeliveryPaperPresets.WinDmOrientPortrait, a5Port.Orientation);

        var a4TwoUp = DeliveryPrintPlanner.MatchPrinterPaper(DeliveryPaperPresets.A4TwoUp, k200Forms);
        Assert.Equal(DeliveryPaperPresets.WinDmPaperA4, a4TwoUp.PaperSizeId);
        Assert.Equal(DeliveryPaperPresets.WinDmOrientPortrait, a4TwoUp.Orientation);

        var genericForms = new List<PrinterPaperForm>
        {
            new(DeliveryPaperPresets.WinDmPaperA4, "A4", 210, 297),
            new(DeliveryPaperPresets.WinDmPaperA5, "A5", 148, 210)
        };
        var fallbackA5 = DeliveryPrintPlanner.MatchPrinterPaper(DeliveryPaperPresets.A5LandscapeA5R, genericForms);
        Assert.Equal(DeliveryPaperPresets.WinDmPaperA5, fallbackA5.PaperSizeId);
        Assert.Equal(DeliveryPaperPresets.WinDmOrientLandscape, fallbackA5.Orientation);

        var minimalForms = new List<PrinterPaperForm>
        {
            new(DeliveryPaperPresets.WinDmPaperA4, "A4", 210, 297)
        };
        var custom = DeliveryPrintPlanner.MatchPrinterPaper(DeliveryPaperPresets.A5LandscapeA5R, minimalForms);
        Assert.Equal(DeliveryPaperPresets.WinDmPaperUser, custom.PaperSizeId);
        Assert.Equal(210, custom.CustomWidthMm);
        Assert.Equal(148, custom.CustomHeightMm);
    }

    [Fact]
    public void RenderDeliveryPreviewProducesCrisp1To1BitmapsAndRotatesAccurately()
    {
        var order = new OutboundOrderItem
        {
            Code = "D-20261224-001",
            Type = "销售出库",
            CustomerName = "诸城测试客户有限公司",
            DepartureTime = 1797955200,
            Remark = "请当场清点数量"
        };
        var materials = Enumerable.Range(1, 10)
            .Select(i => new OutboundOrderMaterial
            {
                Index = i,
                Name = $"内六角圆柱头螺栓-{i}",
                Model = $"M8×{20 + i * 5}",
                Specification = "304不锈钢",
                Unit = "个",
                Quantity = i * 10m
            })
            .ToList();
        var doc = new DeliveryPrintDocument(order, materials, "诸城市双喜机械有限公司");

        void AssertPreset(string preset, int wantW, int wantH)
        {
            var plan = DeliveryPrintPlanner.BuildPlan(materials, preset, 2);
            var img = DeliveryGdiPrintEngine.RenderPreviewBgra(doc, plan, 0, dpi: 150);
            Assert.Equal(wantW, img.Width);
            Assert.Equal(wantH, img.Height);

            var darkPixels = 0;
            for (var i = 0; i < img.Pixels.Length; i += 4)
            {
                if (img.Pixels[i] < 200 || img.Pixels[i + 1] < 200 || img.Pixels[i + 2] < 200)
                {
                    darkPixels++;
                }
            }
            Assert.True(darkPixels > 5000, $"{preset} 渲染墨迹像素过少：{darkPixels}");
        }

        // 150 DPI: 210mm -> 1240px, 148mm -> 874px, 297mm -> 1754px
        AssertPreset(DeliveryPaperPresets.A5LandscapeA5R, 1240, 874);
        AssertPreset(DeliveryPaperPresets.A5Portrait, 874, 1240);
        AssertPreset(DeliveryPaperPresets.A4TwoUp, 1240, 1754);

        var rotPlan = DeliveryPrintPlanner.BuildPlan(materials, DeliveryPaperPresets.A5LandscapeRotated, 1);
        var src = DeliveryGdiPrintEngine.RenderPreviewBgra(doc, rotPlan, 0, dpi: 150);
        var rotated = DeliveryGdiPrintEngine.RotateBgra90Cw(src);
        Assert.Equal(src.Height, rotated.Width);
        Assert.Equal(src.Width, rotated.Height);
    }

    [Fact]
    public void DeliveryPrintTitleResolverPrefersOrderOperatingEntitySnapshotOverFallback()
    {
        var orderWithFull = new OutboundOrderItem
        {
            OperatingEntityName = "正时金属制品有限公司",
            OperatingEntityShortName = "正时金属"
        };
        Assert.Equal("正时金属制品有限公司", DeliveryPrintTitleResolver.Resolve(orderWithFull, "默认企业"));

        var orderWithShortOnly = new OutboundOrderItem
        {
            OperatingEntityShortName = "正时五金"
        };
        Assert.Equal("正时五金", DeliveryPrintTitleResolver.Resolve(orderWithShortOnly, "默认企业"));

        var legacyOrder = new OutboundOrderItem();
        Assert.Equal("默认企业", DeliveryPrintTitleResolver.Resolve(legacyOrder, "默认企业"));
    }

    [Fact]
    public void DeliveryTableColumnsMatchExpectedLayoutAndSumTo100()
    {
        var cols = DeliveryTableColumns.Default;
        Assert.Equal(8, cols.Count);
        Assert.Equal(100, cols.Sum(c => c.WidthPercent));
        Assert.Equal(
            [
                ("index", "序号", 6),
                ("name", "物料名称", 16),
                ("model", "型号", 19),
                ("specification", "规格", 25),
                ("unit", "单位", 5),
                ("quantity", "发货数量", 10),
                ("actual_quantity", "实收(改)", 10),
                ("remark", "备注", 9)
            ],
            cols.Select(c => (c.Key, c.Title, c.WidthPercent)).ToArray());
    }

    [Fact]
    public void DeliveryPrintLabelsAndSignDateLayoutReserveGenerousHandwritingWidths()
    {
        Assert.Equal("出库日期", DeliveryPrintLabels.OutboundDate);
        Assert.Equal("签收日期", DeliveryPrintLabels.ReceiptDate);

        var landscapeSpec = DeliverySignLayout.ForPaper(DeliveryPaperPresets.Specs[DeliveryPaperPresets.A5LandscapeA5R]);
        var portraitSpec = DeliverySignLayout.ForPaper(DeliveryPaperPresets.Specs[DeliveryPaperPresets.A5Portrait]);
        var a4Spec = DeliverySignLayout.ForPaper(DeliveryPaperPresets.Specs[DeliveryPaperPresets.A4TwoUp]);

        Assert.Equal(DeliverySignLayout.Landscape, landscapeSpec);
        Assert.Equal(DeliverySignLayout.Landscape, a4Spec);
        Assert.Equal(DeliverySignLayout.Portrait, portraitSpec);

        Assert.True(landscapeSpec.YearBlankMinMm >= 20.0);
        Assert.True(landscapeSpec.MonthDayBlankMinMm >= 14.0);
        Assert.True(portraitSpec.YearBlankMinMm >= 16.0);
        Assert.True(portraitSpec.MonthDayBlankMinMm >= 11.0);
        Assert.DoesNotContain(typeof(DeliveryPrintLabels).GetFields().Select(f => f.GetRawConstantValue()?.ToString()), v => v is "发货人" or "送货人");

        // 模拟 150 DPI 下可用留白宽度（约 57mm ≈ 337px），验证年月日按 1.5:1:1 分配且宽度充足
        var blanks = DeliverySignLayout.ComputeDateBlankWidthsPx(337, landscapeSpec);
        Assert.Equal(337, blanks.YearWidthPx + blanks.MonthWidthPx + blanks.DayWidthPx);
        Assert.True(blanks.YearWidthPx > blanks.MonthWidthPx);
        Assert.InRange(blanks.YearWidthPx, 138, 152);
        Assert.InRange(blanks.MonthWidthPx, 92, 102);
        Assert.InRange(blanks.DayWidthPx, 92, 102);

        // 出库日期优先取 departure_time，缺省回退 created_at
        Assert.Equal(1797955200, DeliveryPrintPlanner.ResolveOutboundDateUnix(new OutboundOrderItem { DepartureTime = 1797955200, CreatedAt = 1797868800 }));
        Assert.Equal(1797868800, DeliveryPrintPlanner.ResolveOutboundDateUnix(new OutboundOrderItem { DepartureTime = 0, CreatedAt = 1797868800 }));
        Assert.Equal(0, DeliveryPrintPlanner.ResolveOutboundDateUnix(null));
    }
}
