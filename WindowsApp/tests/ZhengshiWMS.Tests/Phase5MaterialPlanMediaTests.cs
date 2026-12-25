using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Xunit;
using ZhengshiWMS.App.Modules.Materials;
using ZhengshiWMS.App.Modules.Media;
using ZhengshiWMS.App.Modules.Plan;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Tests;

internal sealed class FakeClipboardService : IClipboardService
{
    public string? LastText { get; private set; }
    public void SetText(string text) => LastText = text;
}

public sealed class Phase5MaterialPlanMediaTests
{
    [Fact]
    public void MaterialQuoteCalculatorBuilds26DefaultsComputesSalesProfitMarginAndValidatesInputs()
    {
        var defaults = MaterialQuoteCalculator.BuildDefaultCostItems();
        Assert.Equal(26, defaults.Count);
        Assert.Single(defaults, x => x.Enabled);
        Assert.Equal("material", defaults[0].CategoryCode);
        Assert.Equal("原材料", defaults[0].Name);

        // 历史 packing / freight 规范归类为 packing_logistics
        var normalized = MaterialQuoteCalculator.NormalizeCostItems(
        [
            new MaterialQuoteCostItem { Index = 2, CategoryCode = "freight", Name = "运费", Enabled = true, Amount = 15m },
            new MaterialQuoteCostItem { Index = 1, CategoryCode = "packing", Name = "纸箱", Enabled = true, Amount = 5m },
            new MaterialQuoteCostItem { Index = 1, CategoryCode = "material", Name = "原材料", Enabled = true, Amount = 80m },
        ]);
        Assert.Equal(["material", "packing_logistics", "packing_logistics"], normalized.Select(x => x.CategoryCode).ToArray());
        Assert.Equal([1, 1, 2], normalized.Select(x => x.Index).ToArray());

        // 详细模式：成本 100 + 利润 20 -> 销售利润率 = 20 / 120 = 0.16667，税率 13% -> 税额 15.6，测算含税 135.6
        var detailed = MaterialQuoteCalculator.Calculate(
            MaterialQuoteModes.Detailed,
            normalized,
            simplePrice: 0m,
            profitAmount: 20m,
            taxRateFraction: 0.13m,
            manualFinalPrice: 0m);
        Assert.Equal(100m, detailed.TotalCost);
        Assert.Equal(20m, detailed.ProfitAmount);
        Assert.Equal(120m, detailed.BaseWithoutTax);
        Assert.Equal(0.16667m, detailed.ProfitRate);
        Assert.Equal(15.600m, detailed.TaxAmount);
        Assert.Equal(135.600m, detailed.ComputedFinalPrice);
        Assert.Equal(135.600m, detailed.EffectiveFinalPrice);

        // 手动最终报价覆盖
        var overridden = MaterialQuoteCalculator.Calculate(
            MaterialQuoteModes.Detailed,
            normalized,
            simplePrice: 0m,
            profitAmount: 20m,
            taxRateFraction: 0.13m,
            manualFinalPrice: 140m);
        Assert.Equal(140m, overridden.EffectiveFinalPrice);

        // 简单模式
        var simple = MaterialQuoteCalculator.Calculate(
            MaterialQuoteModes.Simple,
            null,
            simplePrice: 50m,
            profitAmount: 99m,
            taxRateFraction: 0.13m,
            manualFinalPrice: 0m);
        Assert.Equal(0m, simple.TotalCost);
        Assert.Equal(50m, simple.BaseWithoutTax);
        Assert.Equal(6.500m, simple.TaxAmount);
        Assert.Equal(56.500m, simple.EffectiveFinalPrice);

        // 物料校验（不依赖物料分类）
        Assert.Null(MaterialQuoteCalculator.ValidateMaterialSave(
            new MaterialSaveRequest { Name = "内六角螺栓", Model = "M10×30", Specification = "304", Quantity = 0m },
            isCreate: true));
        Assert.NotNull(MaterialQuoteCalculator.ValidateMaterialSave(
            new MaterialSaveRequest { Name = "", Model = "M10×30", Specification = "304", Quantity = 0m },
            isCreate: true));

        // 计划校验（采购必填供应商、生产必填客户）
        Assert.NotNull(MaterialQuoteCalculator.ValidatePlanAdd(new PlanAddRequest { Type = PlanTypes.Purchase, MaterialId = "m1", MaterialQuantity = 5, Deadline = "2026-12-30" }));
        Assert.Null(MaterialQuoteCalculator.ValidatePlanAdd(new PlanAddRequest { Type = PlanTypes.Purchase, SupplierId = "s1", MaterialId = "m1", MaterialQuantity = 5, Deadline = "2026-12-30" }));
        Assert.NotNull(MaterialQuoteCalculator.ValidatePlanAdd(new PlanAddRequest { Type = PlanTypes.Production, SupplierId = "s1", MaterialId = "m1", MaterialQuantity = 5, Deadline = "2026-12-30" }));
        Assert.Null(MaterialQuoteCalculator.ValidatePlanAdd(new PlanAddRequest { Type = PlanTypes.Production, CustomerId = "c1", MaterialId = "m1", MaterialQuantity = 5, Deadline = "2026-12-30" }));

        // 缩略图拼装（非 svg 追加后缀，svg 不追加）
        Assert.Equal("https://wms.file.goexc.cn/images/abc.jpg_148x148", MaterialQuoteCalculator.BuildImageUrl("https://wms.file.goexc.cn/images/", "abc.jpg", "_148x148"));
        Assert.Equal("https://wms.file.goexc.cn/images/icon.svg", MaterialQuoteCalculator.BuildImageUrl("https://wms.file.goexc.cn/images/", "icon.svg", "_148x148"));
    }

    [Fact]
    public async Task WmsApiClientHandlesCsvExportJsonErrorsDeletePlanJsonBodyAndPlanSizeClamp()
    {
        string? capturedDeletePlanBody = null;
        string? capturedDeletePlanQuery = null;
        string? capturedPlanListQuery = null;
        string? capturedDeleteImageQuery = null;

        var csvPayload = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("报价单号,最终单价\r\nMQ-001,12.500\r\n")).ToArray();

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Delete && path == ApiRoutes.Plan)
            {
                capturedDeletePlanQuery = req.RequestUri.Query;
                capturedDeletePlanBody = req.Content is not null ? await req.Content.ReadAsStringAsync() : null;
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            if (req.Method == HttpMethod.Get && path == ApiRoutes.Plan)
            {
                capturedPlanListQuery = req.RequestUri.Query;
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } });
            }
            if (req.Method == HttpMethod.Delete && path == ApiRoutes.ImagesUpload)
            {
                capturedDeleteImageQuery = req.RequestUri.Query;
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            if (req.Method == HttpMethod.Post && path == ApiRoutes.MaterialQuoteExport)
            {
                var body = await req.Content!.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.GetProperty("id").GetString() == "bad-id")
                {
                    // 模拟后端业务失败返回 HTTP 200 + application/json
                    return StubHttpMessageHandler.JsonResponse(new { code = 400, msg = "来源出库单已失效，无法导出" });
                }

                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(csvPayload)
                };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("text/csv") { CharSet = "utf-8" };
                resp.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileNameStar = "双喜机械-MQ-001.csv"
                };
                return resp;
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http, baseUrl: "https://wmsx.example.test");

        // 1. DELETE /plan 必须使用 JSON Body，且 GET /plan size 上限严格钳制到 50
        await client.RemovePlanAsync("plan-123");
        Assert.True(string.IsNullOrEmpty(capturedDeletePlanQuery));
        Assert.NotNull(capturedDeletePlanBody);
        using (var delDoc = JsonDocument.Parse(capturedDeletePlanBody!))
        {
            Assert.Equal("plan-123", delDoc.RootElement.GetProperty("id").GetString());
        }

        await client.GetPlansAsync(new PlanPageQuery { Page = 1, Size = 100 });
        Assert.Contains("size=50", capturedPlanListQuery);

        // 2. DELETE /images 使用 Query String
        await client.RemoveImageAsync("abc/123.jpg");
        Assert.Contains("key=abc%2F123.jpg", capturedDeleteImageQuery);

        // 3. 导出 CSV 成功解析 UTF-8 文件名及 BOM 内容
        var csvResult = await client.ExportMaterialQuoteAsync("ok-id");
        Assert.Equal("双喜机械-MQ-001.csv", csvResult.FileName);
        Assert.Equal(csvPayload, csvResult.Bytes);

        // 4. 导出失败返回 HTTP 200 + application/json 时必须抛出 ApiBusinessException
        var ex = await Assert.ThrowsAsync<ApiBusinessException>(() => client.ExportMaterialQuoteAsync("bad-id"));
        Assert.Equal(400, ex.Code);
        Assert.Contains("来源出库单已失效", ex.Message);
    }

    [Fact]
    public async Task MaterialQuoteEditorViewModelExecutesDraftSubmitPriceAndVoidWorkflow()
    {
        var quoteStatus = MaterialQuoteStatuses.Draft;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Post && path == ApiRoutes.MaterialQuote)
            {
                quoteStatus = MaterialQuoteStatuses.Draft;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        id = "q-1",
                        quote_no = "MQ-20261225-0001",
                        delivery_id = "del-1",
                        quote_mode = "detailed",
                        status = quoteStatus,
                        total_cost = 100m,
                        profit_amount = 20m,
                        profit_rate = 0.16667m,
                        tax_rate = 0.13m,
                        tax_amount = 15.6m,
                        final_price = 135.6m,
                        source_valid = true
                    }
                }));
            }
            if (req.Method == HttpMethod.Put && path == ApiRoutes.MaterialQuote)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { id = "q-1", quote_no = "MQ-20261225-0001", delivery_id = "del-1", quote_mode = "detailed", status = "draft", final_price = 135.6m, source_valid = true }
                }));
            }
            if (req.Method == HttpMethod.Post && path == ApiRoutes.MaterialQuoteSubmit)
            {
                quoteStatus = MaterialQuoteStatuses.Quoted;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { id = "q-1", quote_no = "MQ-20261225-0001", delivery_id = "del-1", quote_mode = "detailed", status = quoteStatus, final_price = 135.6m, source_valid = true }
                }));
            }
            if (req.Method == HttpMethod.Post && path == ApiRoutes.MaterialQuotePrice)
            {
                quoteStatus = MaterialQuoteStatuses.Priced;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { id = "q-1", quote_no = "MQ-20261225-0001", delivery_id = "del-1", quote_mode = "detailed", status = quoteStatus, final_price = 138m, source_valid = true }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        var dialogs = new FakeDialogService { PromptTextResult = "138.000", ConfirmResult = true };
        var delivery = new NewCustomerMaterialItem { Id = "del-1", CustomerName = "双喜机械", MaterialName = "螺栓", MaterialModel = "M10", MaterialUnit = "个" };

        var vm = new MaterialQuoteEditorViewModel(client, dialogs, delivery, null);
        vm.CostGroups[0].Items[0].AmountText = "100";
        vm.ProfitAmountText = "20";
        vm.TaxRatePercentText = "13";

        Assert.Equal(100m, vm.TotalCost);
        Assert.Equal(135.600m, vm.EffectiveFinalPrice);

        await vm.SubmitQuoteCommand.ExecuteAsync(null);
        Assert.Equal("q-1", vm.QuoteId);
        Assert.Equal(MaterialQuoteStatuses.Quoted, vm.Status);
        Assert.True(vm.CanConvertToPrice);

        await vm.ConvertToPriceCommand.ExecuteAsync(null);
        Assert.Equal(MaterialQuoteStatuses.Priced, vm.Status);
        Assert.False(vm.IsEditable);
        Assert.False(vm.CanVoid);
        Assert.True(vm.HasChanges);
    }

    [Fact]
    public async Task PlanListAndImageLibraryViewModelsEnforceOneWayPlanStatusAndCopyImageUrl()
    {
        var updatedStatus = string.Empty;
        var deletedImageKey = string.Empty;

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == ApiRoutes.Plan)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 2,
                        list = new object[]
                        {
                            new { id = "p1", type = "采购计划", status = "执行中", supplier_name = "华东钢材", material_name = "圆钢", material_model = "Φ20", material_quantity = 10m, material_unit = "吨", deadline = 1798646400L },
                            new { id = "p2", type = "生产计划", status = "已完成", customer_name = "双喜机械", material_name = "螺栓", material_model = "M10", material_quantity = 200m, material_unit = "个", deadline = 1798646400L }
                        }
                    }
                });
            }
            if (req.Method == HttpMethod.Patch && path == ApiRoutes.PlanStatus)
            {
                var body = await req.Content!.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                updatedStatus = doc.RootElement.GetProperty("status").GetString() ?? string.Empty;
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            if (req.Method == HttpMethod.Get && path == ApiRoutes.ImagesUpload)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[] { new { url = "2026/bolt.jpg", alt = "螺栓照片" } }
                    }
                });
            }
            if (req.Method == HttpMethod.Delete && path == ApiRoutes.ImagesUpload)
            {
                deletedImageKey = req.RequestUri.Query;
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var session = new UserSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Login = new LoginData { Name = "测试员", Mobile = "13800001111", Token = "t" },
            Profile = new UserProfile { Name = "测试员" },
            Permissions = new AccountPermissions
            {
                Buttons =
                [
                    new ButtonPermission { Perms = PermissionCodes.PlanList },
                    new ButtonPermission { Perms = PermissionCodes.PlanStatus },
                    new ButtonPermission { Perms = PermissionCodes.PlanDelete }
                ]
            }
        };

        var planVm = new PlanListViewModel(client, session, dialogs, (_, _) => { });
        await planVm.LoadPageAsync(1);
        Assert.Equal(2, planVm.Items.Count);
        Assert.True(planVm.Items[0].CanMutate);
        Assert.False(planVm.Items[1].CanMutate);

        await planVm.MarkCompletedCommand.ExecuteAsync(planVm.Items[0]);
        Assert.Equal(PlanStatuses.Completed, updatedStatus);

        var clipboard = new FakeClipboardService();
        var imageVm = new ImageLibraryViewModel(client, dialogs, clipboard, (_, _) => { });
        await imageVm.LoadPageAsync(1);
        Assert.Single(imageVm.Items);

        imageVm.CopyUrlCommand.Execute(imageVm.Items[0]);
        Assert.EndsWith("2026/bolt.jpg", clipboard.LastText);

        await imageVm.DeleteCommand.ExecuteAsync(imageVm.Items[0]);
        Assert.Contains("key=2026%2Fbolt.jpg", deletedImageKey);
    }
}
