using System.IO;
using System.Net.Http;
using System.Text.Json;
using ClosedXML.Excel;
using Xunit;
using ZhengshiWMS.App.Modules.Outbound;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Infrastructure.Export;
using ZhengshiWMS.Infrastructure.Printing;

namespace ZhengshiWMS.Tests;

public sealed class Phase2OutboundTests
{
    [Fact]
    public void OutboundDomainHelperMatchesWebNameMaskPricePriorityAndDeviationRules()
    {
        Assert.Equal("双喜", OutboundDomainHelper.ShortenCustomerName("诸城市双喜机械有限公司"));
        Assert.Equal("正时", OutboundDomainHelper.ShortenCustomerName("山东省潍坊市正时装备制造有限责任公司"));

        var prices = new List<MaterialPriceItem>
        {
            new() { Price = 5.0m, Since = 300, SourceType = "outbound", SourceValid = false },
            new() { Price = 2.0m, Since = 200, SourceType = "outbound", SourceValid = true },
            new() { Price = 1.8m, Since = 150, SourceType = "material_quote", SourceValid = true },
            new() { Price = 1.9m, Since = 180, SourceType = "material_quote", SourceValid = true }
        };

        var sorted = OutboundDomainHelper.SortPricesForDisplay(prices);
        Assert.Equal(3, sorted.Count);
        Assert.Equal(2.0m, sorted[0].Price); // 最新在前

        var best = OutboundDomainHelper.PickBestQuotePrice(prices);
        Assert.NotNull(best);
        Assert.Equal("material_quote", best!.SourceType);
        Assert.Equal(1.9m, best.Price); // 报价单优先且取最新

        var refPrice = new MaterialLatestPriceItem { HasPrice = true, Price = 10.0m, AvgQuantity = 20m };
        Assert.Equal(25, OutboundDomainHelper.CalculatePriceDiffPercent(12.5m, refPrice));
        Assert.Equal(-20, OutboundDomainHelper.CalculatePriceDiffPercent(8.0m, refPrice));
        Assert.True(OutboundDomainHelper.IsQuantityAnomaly(101m, refPrice));
        Assert.False(OutboundDomainHelper.IsQuantityAnomaly(100m, refPrice));
    }

    [Fact]
    public async Task OutboundFinanceApproveAutoFillsPricesDetectsDiffAndSubmitsOrRejects()
    {
        string? approvePayload = null;
        string? rejectPayload = null;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.OperatingEntityOptions)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[] { new { id = "ent-1", name = "诸城市双喜机械有限公司", short_name = "双喜机械", is_default = true, status = "active" } }
                });
            }
            if (path == ApiRoutes.OutboundMaterials)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { id = "l1", order_code = "O-001", material_id = "m1", index = 1, name = "螺栓", model = "M10", specification = "304", unit = "个", quantity = 120m, price = 0m, tax_mode = "tax_included" },
                        new { id = "l2", order_code = "O-001", material_id = "m2", index = 2, name = "螺母", model = "M10", specification = "304", unit = "个", quantity = 50m, price = 0.5m, tax_mode = "tax_excluded" }
                    }
                });
            }
            if (path == ApiRoutes.MaterialLatestPrices)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { material_id = "m1", price = 1.25m, since = 1797000000L, source_type = "material_quote", has_price = true, avg_quantity = 20m }
                    }
                });
            }
            if (path == ApiRoutes.OutboundFinanceApprove)
            {
                approvePayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "核价审核通过" });
            }
            if (path == ApiRoutes.OutboundFinanceReject)
            {
                rejectPayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "已退回待签收" });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService { ConfirmResult = true, PromptTextResult = "签字照片模糊" };
        var order = new OutboundOrderItem
        {
            Id = "ord-1",
            Code = "O-001",
            Status = OutboundStatuses.Signed,
            FinanceStatus = "pending_review",
            ArStatus = "pending",
            Type = OutboundTypes.Sale,
            CustomerId = "cus-1",
            CustomerName = "华泰钢构",
            OperatingEntityId = "ent-1",
            RevisionNo = 3,
            ReceiptTime = 1797955200,
            TaxMode = TaxModes.Included,
            PartnerDefaultTaxMode = TaxModes.Included,
            DeliveryChanged = true,
            DispatchMaterials =
            [
                new() { MaterialId = "m1", Name = "螺栓", Model = "M10", Unit = "个", Quantity = 100m },
                new() { MaterialId = "m3", Name = "垫片", Model = "D10", Unit = "个", Quantity = 30m }
            ]
        };

        var vm = new OutboundFinanceApproveViewModel(apiClient, dialogs, order);
        await vm.InitializeAsync();

        Assert.Equal(2, vm.Lines.Count);
        // 待核价的 0 元行不自动预填参考单价，输入框保持为空，交由用户自行选择或填写
        Assert.Equal(0m, vm.Lines[0].Price);
        Assert.Equal(string.Empty, vm.Lines[0].PriceText);
        Assert.False(vm.Lines[0].AutoFilled);
        Assert.Equal(1.25m, vm.Lines[0].RefPrice?.Price);
        Assert.Equal(0.5m, vm.Lines[1].Price);
        Assert.Equal("0.5", vm.Lines[1].PriceText);
        Assert.True(vm.Lines[0].HasDiffHint); // 原发 100 vs 实交 120
        Assert.True(vm.Lines[0].IsQtyAnomaly); // 120 > 20 * 5
        Assert.True(vm.Lines[1].IsAddedOnSite); // 不在 dispatch_materials 中
        Assert.Single(vm.RemovedSnapshots); // m3 被现场取消
        Assert.Equal("m3", vm.RemovedSnapshots[0].MaterialId);

        // 用户自行选定单价后汇总准确
        vm.Lines[0].SetPrice(1.25m);
        Assert.Equal("1.25", vm.Lines[0].PriceText);
        Assert.Equal(120m * 1.25m + 50m * 0.5m, vm.TotalMaterialAmount);
        Assert.Equal(120m * 1.25m, vm.TaxableAmount); // m2 为未税不入开票池

        var succeeded = false;
        vm.CompletedSucceeded += () => succeeded = true;
        await vm.ApproveAsync();
        Assert.True(succeeded);
        Assert.NotNull(approvePayload);
        using (var doc = JsonDocument.Parse(approvePayload!))
        {
            Assert.Equal("O-001", doc.RootElement.GetProperty("code").GetString());
            Assert.Equal(3, doc.RootElement.GetProperty("revision_no").GetInt64());
            Assert.Equal(2, doc.RootElement.GetProperty("materials").GetArrayLength());
        }

        // 退回重签
        succeeded = false;
        await vm.RejectAsync();
        Assert.True(succeeded);
        Assert.NotNull(rejectPayload);
        using (var rejectDoc = JsonDocument.Parse(rejectPayload!))
        {
            Assert.Equal("O-001", rejectDoc.RootElement.GetProperty("code").GetString());
            Assert.Equal(3, rejectDoc.RootElement.GetProperty("revision_no").GetInt64());
            Assert.Equal("签字照片模糊", rejectDoc.RootElement.GetProperty("reason").GetString());
        }
    }

    [Fact]
    public async Task OutboundReviseAutoFillsQuotesAndDeletesHistoricalPrice()
    {
        var deletedPriceUri = string.Empty;
        var revisedCalled = false;

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.OutboundMaterials)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { id = "l1", order_code = "O-002", material_id = "m1", index = 1, name = "螺栓", model = "M12", specification = "8.8", unit = "个", quantity = 10m, price = 0m, tax_mode = "tax_included" }
                    }
                }));
            }
            if (path == ApiRoutes.MaterialPrices && req.Method == HttpMethod.Get)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { price = 3.5m, since = 1797000000L, customer_id = "cus-1", customer_name = "诸城市华泰有限公司", source_type = "outbound", source_valid = true },
                        new { price = 3.2m, since = 1796000000L, customer_id = "cus-1", customer_name = "诸城市华泰有限公司", source_type = "material_quote", source_valid = true }
                    }
                }));
            }
            if (path == ApiRoutes.MaterialPrices && req.Method == HttpMethod.Delete)
            {
                deletedPriceUri = req.RequestUri.PathAndQuery;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "删除成功" }));
            }
            if (path == ApiRoutes.OutboundRevise)
            {
                revisedCalled = true;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "修改成功" }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var order = new OutboundOrderItem { Id = "ord-2", Code = "O-002", CustomerId = "cus-1", CustomerName = "华泰" };
        var vm = new OutboundReviseViewModel(apiClient, dialogs, order);

        await vm.InitializeAsync();
        await vm.LoadPricesForSelectedLineAsync(vm.Lines[0]);
        Assert.Equal(2, vm.SelectedMaterialPrices.Count);
        Assert.Equal(1, vm.UnpricedCount);

        // 一键带入最新报价（报价单 3.2 优先于历史成交 3.5）
        await vm.ApplyLatestQuotesAsync();
        Assert.Equal(3.2m, vm.Lines[0].Price);
        Assert.Equal(0, vm.UnpricedCount);
        Assert.Equal(32.0m, vm.TotalAmount);

        // 删除非报价单历史价
        var deletableTag = vm.SelectedMaterialPrices.First(t => t.CanDelete);
        await vm.DeleteHistoricalPriceAsync(deletableTag);
        Assert.Contains("id=m1", deletedPriceUri);
        Assert.Contains("customer_id=cus-1", deletedPriceUri);
        Assert.Contains("price=3.5", deletedPriceUri);

        await vm.SubmitAsync();
        Assert.True(revisedCalled);
    }

    [Fact]
    public async Task OutboundRemovePreviewClearsTokenOn409AndBlocksRetryWithoutFreshPreview()
    {
        var removeResultCode = 409;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.OutboundRemovePreview)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        id = "ord-9",
                        code = "O-009",
                        customer_name = "客户甲",
                        status = "已签收",
                        allowed = true,
                        block_reason = "",
                        preview_token = new string('a', 64),
                        transaction_count = 1,
                        receivable_reduction = 500m,
                        receivable_before = 800m,
                        credit_before = 0m,
                        receivable_after = 300m,
                        credit_after = 0m,
                        inventorys = Array.Empty<object>()
                    }
                }));
            }
            if (path == ApiRoutes.OutboundRemove && req.Method == HttpMethod.Delete)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = removeResultCode,
                    msg = removeResultCode == 200 ? "删除成功" : "conflict"
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var vm = new OutboundRemoveViewModel(apiClient, "ord-9", "O-009");

        await vm.RefreshPreviewAsync();
        Assert.True(vm.CanSubmit);
        Assert.Equal("¥500.0000", vm.ReceivableReductionDisplay);

        // 409 冲突必须立即清空预览和 token，禁止复用
        await vm.ConfirmRemoveAsync();
        Assert.Null(vm.Preview);
        Assert.False(vm.CanSubmit);
        Assert.Contains("重新预览", vm.ErrorMessage);

        // 重新预览后再提交成功
        removeResultCode = 200;
        var removed = false;
        vm.RemovedSucceeded += () => removed = true;
        await vm.RefreshPreviewAsync();
        Assert.True(vm.CanSubmit);
        await vm.ConfirmRemoveAsync();
        Assert.True(removed);
    }

    [Fact]
    public void OutboundReportBuilderGeneratesGroupedExcelAndMultiPageA4LandscapePrintPlan()
    {
        var records = new List<OutboundOrderRecord>
        {
            new() { Code = "O-001", OrderCode = "O-001", OperatingEntityName = "诸城市双喜机械有限公司", DepartureDate = 1796000000, ReceiptDate = 1796086400, MaterialId = "m1", Index = 1, Name = "内六角螺栓", Model = "M10×30", Specification = "304", Unit = "个", Price = 1.500m, Quantity = 100m },
            new() { Code = "O-002", OrderCode = "O-002", OperatingEntityName = "诸城市双喜机械有限公司", DepartureDate = 1796172800, ReceiptDate = 1796259200, MaterialId = "m1", Index = 1, Name = "内六角螺栓", Model = "M10×30", Specification = "304", Unit = "个", Price = 1.500m, Quantity = 200m },
            new() { Code = "O-002", OrderCode = "O-002", OperatingEntityName = "诸城市双喜机械有限公司", DepartureDate = 1796172800, ReceiptDate = 1796259200, MaterialId = "m2", Index = 2, Name = "弹簧垫片", Model = "D10", Specification = "65Mn", Unit = "箱", Price = 0m, Quantity = 5m }
        };

        var snap = OutboundReportBuilder.Analyze(records);
        Assert.Equal(2, snap.OrderCount);
        Assert.Equal(2, snap.MaterialKindCount);
        Assert.Equal(1, snap.UnpricedLineCount);
        Assert.Equal(450m, snap.TotalAmount);
        Assert.Equal("300 个 / 5 箱", snap.UnitSummaryText);
        Assert.Equal("肆佰伍拾元整", snap.ChineseUpperAmount);

        // 验证 Excel 导出（含分组纵合并 + 黄底总计行）
        var tempDir = Path.Combine(Path.GetTempPath(), "zhengshi-wms-p2-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var xlsxPath = Path.Combine(tempDir, "by-material.xlsx");
            var sheet = OutboundReportBuilder.BuildExcelSheet(snap, OutboundReportViewMode.ByMaterial, "诸城市双喜机械有限公司", "华泰钢构", "2026-12-01", "2026-12-25");
            new ClosedXmlReportExporter().ExportWorkbook(xlsxPath, [sheet]);

            using var wb = new XLWorkbook(xlsxPath);
            var ws = wb.Worksheet("按物料导出");
            Assert.Equal("序号", ws.Cell(3, 1).GetString());
            // 总计行位于第 7 行（1 标题 + 2 客户 + 3 表头 + 4..6 三行数据 + 7 总计）
            Assert.Equal("总计", ws.Cell(7, 1).GetString());
            Assert.Contains("肆佰伍拾元整", ws.Cell(7, 2).GetString());
            Assert.Equal(450m, ws.Cell(7, 11).GetValue<decimal>());
            // m1 两行数据（行 5-6，因为 D10 排在 M10 之前）必须被垂直合并
            Assert.Contains(ws.MergedRanges, r => r.RangeAddress.FirstAddress.ColumnNumber == 2 && r.RangeAddress.FirstAddress.RowNumber == 5 && r.RangeAddress.LastAddress.RowNumber == 6);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }

        // 验证 A4 横向多页分页 + 跨页合并单元格自动拆分 + 离屏位图渲染
        var manyRecords = Enumerable.Range(1, 25).Select(i => new OutboundOrderRecord
        {
            Code = $"O-{i:000}",
            OrderCode = $"O-{i:000}",
            MaterialId = "m-big",
            Index = 1,
            Name = "超长分组螺栓",
            Model = "M16×80",
            Specification = "8.8级",
            Unit = "个",
            Price = 2.0m,
            Quantity = 10m,
            DepartureDate = 1796000000 + i * 3600,
            ReceiptDate = 1796086400 + i * 3600
        }).ToList();

        var bigSnap = OutboundReportBuilder.Analyze(manyRecords);
        var printDoc = OutboundReportBuilder.BuildPrintDocument(bigSnap, OutboundReportViewMode.ByMaterial, "双喜机械", "测试客户", "2026-12-01", "2026-12-25");
        var plan = ReportPrintPlanner.BuildPlan(printDoc, rowsPerPage: 10);

        Assert.Equal(3, plan.Pages.Count);
        Assert.Equal(10, plan.Pages[0].Rows[0].Cells[0].RowSpan); // 第一页截断为 10 行
        Assert.False(plan.Pages[1].Rows[0].Cells[0].IsCoveredBySpan); // 第二页首行重新开启合并主格
        Assert.Equal(10, plan.Pages[1].Rows[0].Cells[0].RowSpan);
        Assert.Equal(5, plan.Pages[2].Rows[0].Cells[0].RowSpan); // 末页剩余 5 行
        Assert.True(plan.Pages[2].IsLastPage);

        var bgra = ReportA4LandscapePrintEngine.RenderPreviewBgra(printDoc, plan, 0, dpi: 96);
        Assert.True(bgra.Width > bgra.Height); // A4 横向宽 > 高
        Assert.Equal(bgra.Width * bgra.Height * 4, bgra.Pixels.Length);
    }

    [Fact]
    public async Task OutboundListViewModelRespectsPermissionsBadgesAndRouteNavigationToReport()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.OutboundPage)
            {
                var q = req.RequestUri.Query;
                if (q.Contains("pending_finance=1"))
                {
                    return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 4, list = Array.Empty<object>() } }));
                }
                if (q.Contains("status=%E5%B7%B2%E5%87%BA%E5%BA%93"))
                {
                    return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 7, list = Array.Empty<object>() } }));
                }
            }
            if (req.RequestUri!.AbsolutePath == ApiRoutes.CustomerList)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService();

        // 无价格/财务权限账号（仓管）
        var warehouseSession = new UserSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Login = new LoginData { Name = "仓管员", Mobile = "13800001111", Token = "t1" },
            Profile = new UserProfile { Name = "仓管员", CompanyName = "双喜机械" },
            Permissions = new AccountPermissions
            {
                Buttons = [new ButtonPermission { Perms = PermissionCodes.OutboundDispatch }]
            }
        };
        using var whListVm = new OutboundListViewModel(apiClient, warehouseSession, dialogs, () => { }, _ => { }, () => { }, (_, _) => { });
        Assert.False(whListVm.ShowPriceColumn);
        Assert.False(whListVm.CanFinanceApprove);
        Assert.False(whListVm.CanDelete);

        // 财务全权限账号
        var financeSession = new UserSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Login = new LoginData { Name = "财务员", Mobile = "13900002222", Token = "t2" },
            Profile = new UserProfile { Name = "财务员", CompanyName = "双喜机械" },
            Permissions = new AccountPermissions
            {
                Buttons =
                [
                    new ButtonPermission { Perms = PermissionCodes.OutboundFinanceApprove },
                    new ButtonPermission { Perms = PermissionCodes.OutboundDelete }
                ]
            }
        };
        using var finListVm = new OutboundListViewModel(apiClient, financeSession, dialogs, () => { }, _ => { }, () => { }, (_, _) => { });
        Assert.True(finListVm.ShowPriceColumn);
        Assert.True(finListVm.CanFinanceApprove);
        Assert.True(finListVm.CanDelete);

        await finListVm.RefreshBadgesAsync();
        Assert.Equal(7, finListVm.PendingReceiptCount);
        Assert.Equal(4, finListVm.PendingFinanceCount);
        Assert.Equal("待签收 (7)", finListVm.PendingSignQueueLabel);
        Assert.Equal("待财务核价 (4)", finListVm.PendingFinanceQueueLabel);

        // 验证已签收待核价 vs 已核验已锁单按钮互斥
        finListVm.SelectedOrder = new OutboundOrderRowVm(new OutboundOrderItem
        {
            Id = "1", Code = "O-1", Status = OutboundStatuses.Signed, FinanceStatus = "pending_review", InventoryDeducted = false
        }, canViewPrice: true);
        Assert.True(finListVm.CanFinanceApproveSelected);
        Assert.False(finListVm.CanReviseSelected);
        Assert.True(finListVm.CanCorrectSelected);
        Assert.True(finListVm.CanLockSelected);
        Assert.False(finListVm.CanUnlockSelected);

        finListVm.SelectedOrder = new OutboundOrderRowVm(new OutboundOrderItem
        {
            Id = "2", Code = "O-2", Status = OutboundStatuses.Signed, FinanceStatus = "approved", InventoryDeducted = true, LockFlags = ["reconciled"]
        }, canViewPrice: true);
        Assert.False(finListVm.CanFinanceApproveSelected);
        Assert.True(finListVm.CanReviseSelected);
        Assert.False(finListVm.CanCorrectSelected); // 已扣库存不允许原单修正
        Assert.False(finListVm.CanLockSelected);
        Assert.True(finListVm.CanUnlockSelected);

        // 验证 MainViewModel 路由导航至出库报表页
        var cfgStore = new InMemoryConfigStore();
        var sessStore = new InMemorySessionStore();
        var sessionManager = new SessionManager(apiClient, cfgStore, sessStore);
        using var mainVm = new MainViewModel(financeSession, sessionManager, apiClient, new OutboundWorkflowService(apiClient), dialogs);
        await mainVm.NavigateToRouteAsync(RoutePaths.OutboundReport);
        Assert.IsType<OutboundReportViewModel>(mainVm.CurrentViewModel);
        Assert.Equal(RoutePaths.OutboundReport, mainVm.CurrentRoutePath);
        Assert.True(HomeWorkspaceHelper.FindModule(RoutePaths.OutboundReport)!.IsImplemented);
    }

    [Fact]
    public async Task OutboundCorrectSyncsCustomerEntityAndSubmitsAuditReason()
    {
        string? correctPayload = null;
        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.CustomerList)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 2,
                        list = new[]
                        {
                            new { id = "c1", name = "旧客户", operating_entity_id = "e1", default_tax_mode = "tax_included" },
                            new { id = "c2", name = "新客户", operating_entity_id = "e2", default_tax_mode = "tax_included" }
                        }
                    }
                });
            }
            if (path == ApiRoutes.OperatingEntityOptions)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { id = "e1", name = "主体一", short_name = "主体一", status = "active" },
                        new { id = "e2", name = "主体二", short_name = "主体二", status = "active" }
                    }
                });
            }
            if (path == ApiRoutes.OutboundMaterials)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { id = "l1", order_code = "O-010", material_id = "m1", index = 1, name = "螺栓", model = "M8", unit = "个", quantity = 50m, price = 2.0m, tax_mode = "tax_included" }
                    }
                });
            }
            if (path == ApiRoutes.OutboundCorrect)
            {
                correctPayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "修正成功" });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService();
        var order = new OutboundOrderItem
        {
            Id = "ord-10", Code = "O-010", CustomerId = "c1", CustomerName = "旧客户",
            OperatingEntityId = "e1", Type = OutboundTypes.Sale, RevisionNo = 2, TaxMode = TaxModes.Included
        };

        var vm = new OutboundCorrectViewModel(apiClient, dialogs, order);
        await vm.InitializeAsync();
        Assert.Equal("e1", vm.SelectedOperatingEntity?.Id);

        // 切换客户时自动带出客户默认主体 e2
        vm.SelectedCustomer = vm.Customers.First(c => c.Id == "c2");
        Assert.Equal("e2", vm.SelectedOperatingEntity?.Id);

        // 未填修正原因被拦下
        await vm.SubmitAsync();
        Assert.True(vm.HasError);
        Assert.Null(correctPayload);

        var saved = false;
        vm.SavedSucceeded += () => saved = true;
        vm.Reason = "客户录错，更正为新客户";
        await vm.SubmitAsync();
        Assert.True(saved);
        Assert.NotNull(correctPayload);
        using (var correctDoc = JsonDocument.Parse(correctPayload!))
        {
            Assert.Equal("O-010", correctDoc.RootElement.GetProperty("code").GetString());
            Assert.Equal("c2", correctDoc.RootElement.GetProperty("customer_id").GetString());
            Assert.Equal("e2", correctDoc.RootElement.GetProperty("operating_entity_id").GetString());
            Assert.Equal("客户录错，更正为新客户", correctDoc.RootElement.GetProperty("reason").GetString());
        }
    }

    [Fact]
    public async Task OutboundReportViewModelSearchesSwitchesModesAndTriggersPrintPreview()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.CustomerList)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[] { new { id = "c1", name = "华泰钢构", code = "HT01", operating_entity_name = "诸城市双喜机械有限公司" } }
                    }
                }));
            }
            if (path == ApiRoutes.OperatingEntityOptions)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
            }
            if (path == ApiRoutes.OutboundSummary)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { code = "O-101", order_code = "O-101", material_id = "m1", index = 1, name = "螺栓", model = "M10", specification = "304", unit = "个", price = 2.5m, quantity = 40m, departure_date = 1796000000L, receipt_date = 1796086400L }
                    }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService();
        var session = new UserSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Login = new LoginData { Name = "财务" },
            Profile = new UserProfile { Name = "财务", CompanyName = "双喜机械" },
            Permissions = new AccountPermissions
            {
                Buttons = [new ButtonPermission { Perms = PermissionCodes.OutboundPriceView }]
            }
        };

        using var vm = new OutboundReportViewModel(apiClient, session, dialogs, new ClosedXmlReportExporter(), (_, _) => { });
        await vm.OnNavigatedToAsync(new NavigationRequest(RoutePaths.OutboundReport));
        Assert.Single(vm.FilteredCustomers);

        vm.SelectedCustomer = vm.FilteredCustomers[0];
        vm.ApplyDatePresetCommand.Execute("last_month");
        Assert.NotNull(vm.StartDate);
        Assert.NotNull(vm.EndDate);
        Assert.True(vm.StartDate <= vm.EndDate);

        await vm.SearchAsync();
        Assert.True(vm.HasData);
        Assert.Single(vm.DisplayRows);
        Assert.Equal("¥100.000", vm.TotalAmountText);
        Assert.Equal("人民币壹佰元整", vm.ChineseUpperText);

        vm.SwitchViewModeCommand.Execute("order");
        Assert.True(vm.IsOrderMode);
        Assert.Single(vm.DisplayRows);

        vm.PrintReport();
        Assert.NotNull(dialogs.ShownReportPrintDoc);
        Assert.Contains("按单据汇总", dialogs.ShownReportPrintDoc!.ReportSubtitle);
    }

    [Fact]
    public async Task OutboundListViewModelDefaultsToAllQueueAndSwitchesQueuesAccurately()
    {
        var page2Queries = new List<string>();
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.OutboundPage2)
            {
                page2Queries.Add(req.RequestUri.Query);
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 2,
                        list = new object[]
                        {
                            new
                            {
                                id = "1",
                                code = "O-ALL-1",
                                status = OutboundStatuses.Dispatched,
                                type = OutboundTypes.Sale,
                                customer_name = "客户A",
                                operating_entity_short_name = "双喜机械",
                                departure_time = 1797955200L,
                                creator_name = "张仓管",
                                materials = new[]
                                {
                                    new { index = 1, material_id = "m1", name = "六角螺栓", model = "M12×40", specification = "304", unit = "个", quantity = 100m, price = 0m }
                                }
                            },
                            new
                            {
                                id = "2",
                                code = "O-ALL-2",
                                status = OutboundStatuses.Signed,
                                finance_status = "pending_review",
                                type = OutboundTypes.Sale,
                                tax_mode = TaxModes.Included,
                                customer_name = "客户B",
                                operating_entity_short_name = "双喜机械",
                                departure_time = 1797955200L,
                                receipt_time = 1798041600L,
                                total_amount = 250.5m,
                                delivery_changed = true,
                                delivery_remark = "现场少收10个并新增垫片",
                                dispatch_materials = new[]
                                {
                                    new { index = 1, material_id = "m1", name = "六角螺栓", model = "M12×40", specification = "304", unit = "个", quantity = 100m }
                                },
                                materials = new[]
                                {
                                    new { index = 1, material_id = "m1", name = "六角螺栓", model = "M12×40", specification = "304", unit = "个", quantity = 90m, price = 2.5m },
                                    new { index = 2, material_id = "m2", name = "平垫片", model = "M12", specification = "304", unit = "个", quantity = 51m, price = 0.5m }
                                }
                            }
                        }
                    }
                }));
            }
            if (path == ApiRoutes.OutboundPage)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 1, list = Array.Empty<object>() } }));
            }
            if (path == ApiRoutes.CustomerList)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService();
        var session = new UserSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Login = new LoginData { Name = "财务员", Mobile = "13900002222", Token = "t" },
            Profile = new UserProfile { Name = "财务员", CompanyName = "双喜机械" },
            Permissions = new AccountPermissions
            {
                Buttons =
                [
                    new ButtonPermission { Perms = PermissionCodes.OutboundDispatch },
                    new ButtonPermission { Perms = PermissionCodes.OutboundReceipt },
                    new ButtonPermission { Perms = PermissionCodes.OutboundFinanceApprove },
                    new ButtonPermission { Perms = PermissionCodes.OutboundDelete }
                ]
            }
        };

        using var vm = new OutboundListViewModel(apiClient, session, dialogs, () => { }, _ => { }, () => { }, (_, _) => { });
        Assert.Equal(OutboundListViewModel.QueueAllIndex, vm.QueueIndex);
        Assert.True(vm.IsQueueAll);
        Assert.False(vm.IsQueuePendingSign);
        Assert.False(vm.IsQueuePendingFinance);
        Assert.False(vm.IsQueueSigned);
        Assert.True(vm.ShowPriceStatusFilter);

        await vm.InitializeAsync();
        Assert.Single(page2Queries);
        Assert.DoesNotContain("status=", page2Queries[0]);
        Assert.DoesNotContain("pending_finance=", page2Queries[0]);

        // 验证一体化纸单直接内嵌物料明细、差异标记、印章与逐单按钮
        Assert.Equal(2, vm.Orders.Count);
        var dispatchedVoucher = vm.Orders[0];
        Assert.Equal("已出库·待签收", dispatchedVoucher.StampText);
        Assert.Single(dispatchedVoucher.MaterialRows);
        Assert.True(dispatchedVoucher.ShowEditButton);
        Assert.True(dispatchedVoucher.ShowReceiptButton);
        Assert.False(dispatchedVoucher.ShowFinanceApproveButton);
        Assert.True(dispatchedVoucher.ShowDeleteButton);

        var signedVoucher = vm.Orders[1];
        Assert.Equal("待财务核价", signedVoucher.StampText);
        Assert.Equal(2, signedVoucher.MaterialRows.Count);
        Assert.Equal("原发 100", signedVoucher.MaterialRows[0].DispatchDiffText);
        Assert.Equal("现场新增", signedVoucher.MaterialRows[1].DispatchDiffText);
        Assert.True(signedVoucher.MaterialRows[1].IsAddedOnSite);
        Assert.Equal("141", signedVoucher.TotalQuantityText);
        Assert.Equal("¥250.500", signedVoucher.TotalAmountCurrencyText);
        Assert.Contains("贰佰伍拾元伍角整", signedVoucher.ChineseUpperText);
        Assert.True(signedVoucher.ShowFinanceApproveButton);
        Assert.False(signedVoucher.ShowReviseButton);
        Assert.True(signedVoucher.ShowCorrectButton);
        Assert.True(signedVoucher.ShowLockButton);
        Assert.Contains(signedVoucher.ToolbarFlags, f => f.Text == "现场有改数");

        // 快捷筛选芯片：出库类型与定价状态立即触发查询
        await vm.SelectOrderTypeCommand.ExecuteAsync(OutboundTypes.Sale);
        Assert.True(vm.IsTypeSale);
        Assert.Contains("type=", page2Queries[^1]);

        await vm.SelectPriceStatusCommand.ExecuteAsync("has_unpriced");
        Assert.True(vm.IsPriceUnpriced);
        Assert.Contains("price_status=has_unpriced", page2Queries[^1]);

        // 切至待签收：自动重置定价筛选并隐藏定价筛选项，查询 status=已出库
        await vm.SwitchQueueCommand.ExecuteAsync("1");
        Assert.True(vm.IsQueuePendingSign);
        Assert.False(vm.ShowPriceStatusFilter);
        Assert.Equal("", vm.SelectedPriceStatus.Value);
        Assert.Contains("status=%E5%B7%B2%E5%87%BA%E5%BA%93", page2Queries[^1]);
        Assert.DoesNotContain("pending_finance=", page2Queries[^1]);

        // 切至待财务核价：status=已签收 & pending_finance=1
        await vm.SwitchQueueCommand.ExecuteAsync("2");
        Assert.True(vm.IsQueuePendingFinance);
        Assert.True(vm.ShowPriceStatusFilter);
        Assert.Contains("status=%E5%B7%B2%E7%AD%BE%E6%94%B6", page2Queries[^1]);
        Assert.Contains("pending_finance=1", page2Queries[^1]);

        // 切至已签收：status=已签收 & 无 pending_finance
        await vm.SwitchQueueCommand.ExecuteAsync("3");
        Assert.True(vm.IsQueueSigned);
        Assert.Contains("status=%E5%B7%B2%E7%AD%BE%E6%94%B6", page2Queries[^1]);
        Assert.DoesNotContain("pending_finance=", page2Queries[^1]);

        // 切回全部：无 status / pending_finance 过滤
        await vm.SwitchQueueCommand.ExecuteAsync("0");
        Assert.True(vm.IsQueueAll);
        Assert.DoesNotContain("status=", page2Queries[^1]);
        Assert.DoesNotContain("pending_finance=", page2Queries[^1]);
    }
}
