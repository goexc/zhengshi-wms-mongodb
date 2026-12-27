using System.IO;
using System.Net.Http;
using System.Text.Json;
using ClosedXML.Excel;
using Xunit;
using ZhengshiWMS.App.Modules.Inbound;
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

public sealed class Phase3InboundTests
{
    [Fact]
    public void InboundPermissionsAndDomainHelperEnforceWebParityAndPriceIsolation()
    {
        var warehouseButtons = new List<ButtonPermission>
        {
            new() { Perms = PermissionCodes.InboundList },
            new() { Perms = PermissionCodes.InboundAdd }
        };
        Assert.False(PermissionChecker.CanViewInboundPrice(warehouseButtons));
        Assert.True(PermissionChecker.CanAddInbound(warehouseButtons));
        Assert.True(PermissionChecker.CanEditInbound(warehouseButtons));
        Assert.False(PermissionChecker.CanFastInbound(warehouseButtons));
        Assert.False(PermissionChecker.CanFinanceApproveInbound(warehouseButtons));
        Assert.False(PermissionChecker.CanReviseOrCorrectInbound(warehouseButtons));
        Assert.False(PermissionChecker.CanLockInbound(warehouseButtons));
        Assert.False(PermissionChecker.CanDeleteInbound(warehouseButtons));
        Assert.True(PermissionChecker.CanViewInboundRecord(warehouseButtons));

        var financeButtons = new List<ButtonPermission>
        {
            new() { Perms = PermissionCodes.InboundRevise },
            new() { Perms = PermissionCodes.InboundDelete }
        };
        Assert.True(PermissionChecker.CanViewInboundPrice(financeButtons));
        Assert.True(PermissionChecker.CanFinanceApproveInbound(financeButtons));
        Assert.True(PermissionChecker.CanReviseOrCorrectInbound(financeButtons));
        Assert.True(PermissionChecker.CanLockInbound(financeButtons));
        Assert.True(PermissionChecker.CanDeleteInbound(financeButtons));
        Assert.False(PermissionChecker.CanFastInbound(financeButtons));

        var pendingReceipt = new InboundReceiptItem
        {
            Type = InboundTypes.Purchase,
            FinanceStatus = InboundFinanceStatuses.PendingReview,
            Materials = [new InboundMaterialItem { Price = 0m, Quantity = 10m }]
        };
        Assert.True(InboundDomainHelper.IsPendingFinance(pendingReceipt));
        Assert.False(InboundDomainHelper.HasUnpricedMaterial(pendingReceipt)); // 待核价不标为未定价
        Assert.Equal("待财务核价", InboundDomainHelper.StatusBadgeText(pendingReceipt, canViewPrice: true));

        var rejectedReceipt = new InboundReceiptItem
        {
            Type = InboundTypes.Purchase,
            FinanceStatus = InboundFinanceStatuses.PendingReview,
            RejectReason = "送货单照片模糊"
        };
        Assert.Equal("已退回待改", InboundDomainHelper.StatusBadgeText(rejectedReceipt, canViewPrice: false));

        var approvedUnpriced = new InboundReceiptItem
        {
            Type = InboundTypes.Purchase,
            FinanceStatus = InboundFinanceStatuses.Approved,
            UnpricedLineCount = 1,
            Materials = [new InboundMaterialItem { Price = 0m, Quantity = 5m }]
        };
        Assert.True(InboundDomainHelper.HasUnpricedMaterial(approvedUnpriced));
        Assert.Equal("已核验·待补价", InboundDomainHelper.StatusBadgeText(approvedUnpriced, canViewPrice: true));
        Assert.Equal("已核验入账", InboundDomainHelper.StatusBadgeText(approvedUnpriced, canViewPrice: false));
    }

    [Fact]
    public async Task InboundQuickViewModelSupportsRecentSupplierHistoryCopyAndUncertainLock()
    {
        string? postPayload = null;
        string? putPayload = null;
        var failWithNetwork = true;

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.SupplierList)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[]
                        {
                            new { id = "sup-1", name = "华东钢材", code = "S001", operating_entity_id = "ent-1", default_tax_mode = "tax_included" }
                        }
                    }
                });
            }
            if (path == ApiRoutes.CustomerList)
            {
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } });
            }
            if (path == ApiRoutes.OperatingEntityOptions)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[] { new { id = "ent-1", name = "诸城市双喜机械有限公司", short_name = "双喜机械", is_default = true, status = "active" } }
                });
            }
            if (path == ApiRoutes.InboundReceiptRecentSuppliers)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { supplier_id = "sup-1", supplier_name = "华东钢材", supplier_code = "S001", operating_entity_id = "ent-1", receipt_count = 4 }
                    }
                });
            }
            if (path == ApiRoutes.InboundReceipt && req.Method == HttpMethod.Get)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[]
                        {
                            new
                            {
                                id = "hist-1",
                                code = "I-2611-009",
                                type = "采购入库",
                                receiving_date = 1796000000L,
                                materials = new[]
                                {
                                    new { index = 1, id = "mat-1", name = "热轧圆钢", model = "Φ20", specification = "Q235", unit = "吨", quantity = 12.5m }
                                }
                            }
                        }
                    }
                });
            }
            if (path == ApiRoutes.InboundReceiptPartnerMaterials)
            {
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() });
            }
            if (path == ApiRoutes.InboundReceipt && req.Method == HttpMethod.Post)
            {
                if (failWithNetwork)
                {
                    throw new HttpRequestException("simulated timeout");
                }
                postPayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { id = "in-new", code = "I-2612-001" } });
            }
            if (path == ApiRoutes.InboundReceipt && req.Method == HttpMethod.Put)
            {
                putPayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "修改成功" });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService();

        // 1. 新建模式：高频供应商速选 -> 复制历史单 -> 模拟超时锁定 -> 显式解锁后提交成功
        var vm = new InboundQuickViewModel(apiClient, dialogs);
        string? createdCode = null;
        vm.SavedSucceeded += c => createdCode = c;
        await vm.InitializeAsync();

        Assert.Single(vm.RecentSuppliers);
        vm.SelectRecentSupplierCommand.Execute(vm.RecentSuppliers[0]);
        await Task.Delay(50); // 等待异步加载历史单
        Assert.Equal("sup-1", vm.SelectedPartnerId);
        Assert.Equal("ent-1", vm.SelectedOperatingEntity?.Id);

        Assert.Single(vm.HistoryReceipts);
        vm.SelectedHistoryReceipt = vm.HistoryReceipts[0];
        vm.CopyHistoryReceiptCommand.Execute(null);
        Assert.Single(vm.Lines);
        Assert.Equal(12.5m, vm.Lines[0].Quantity);

        await vm.SubmitAsync();
        Assert.True(vm.IsUncertainLocked);
        Assert.False(vm.CanSubmit);
        Assert.Null(createdCode);

        failWithNetwork = false;
        vm.UnlockUncertainSubmitCommand.Execute(null);
        Assert.True(vm.CanSubmit);
        await vm.SubmitAsync();

        Assert.Equal("I-2612-001", createdCode);
        Assert.NotNull(postPayload);
        using (var doc = JsonDocument.Parse(postPayload!))
        {
            Assert.Equal("采购入库", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("sup-1", doc.RootElement.GetProperty("supplier_id").GetString());
            Assert.Equal(12.5m, doc.RootElement.GetProperty("materials")[0].GetProperty("quantity").GetDecimal());
        }

        // 2. 编辑模式：直达第 3 步并提交 PUT 带 revision_no
        var editVm = new InboundQuickViewModel(apiClient, dialogs, new InboundReceiptItem
        {
            Id = "in-edit",
            Code = "I-2612-001",
            RevisionNo = 3,
            Type = InboundTypes.Purchase,
            SupplierId = "sup-1",
            SupplierName = "华东钢材",
            OperatingEntityId = "ent-1",
            RejectReason = "数量有误",
            Materials = [new InboundMaterialItem { Index = 1, Id = "mat-1", Name = "热轧圆钢", Model = "Φ20", Unit = "吨", Quantity = 10m }]
        });
        Assert.Equal(2, editVm.ActiveStep);
        Assert.True(editVm.HasRejectReason);
        await editVm.InitializeAsync();
        editVm.Lines[0].Quantity = 11m;
        await editVm.SubmitAsync();

        Assert.NotNull(putPayload);
        using (var doc = JsonDocument.Parse(putPayload!))
        {
            Assert.Equal("in-edit", doc.RootElement.GetProperty("id").GetString());
            Assert.Equal(3, doc.RootElement.GetProperty("revision_no").GetInt64());
            Assert.Equal(11m, doc.RootElement.GetProperty("materials")[0].GetProperty("quantity").GetDecimal());
        }
    }

    [Fact]
    public async Task InboundFastViewModelSyncsSupplierDefaultsAutoFetchesPricesAndSubmits()
    {
        string? fastPayload = null;
        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.SupplierList)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[]
                        {
                            new { id = "sup-2", name = "齐鲁特钢", code = "S002", operating_entity_id = "ent-2", default_tax_mode = "tax_excluded" }
                        }
                    }
                });
            }
            if (path == ApiRoutes.CustomerList)
            {
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } });
            }
            if (path == ApiRoutes.OperatingEntityOptions)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[] { new { id = "ent-2", name = "双喜分厂", short_name = "双喜分厂", is_default = true, status = "active" } }
                });
            }
            if (path == ApiRoutes.CarrierPage)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { total = 1, list = new[] { new { id = "car-1", name = "顺捷物流", code = "CR01" } } }
                });
            }
            if (path == ApiRoutes.InboundReceiptLatestPrices)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { material_id = "m1", price = 3850.5m, tax_mode = "tax_included", source = "inbound", last_date = 1796500000L, avg_quantity = 5m, count = 3 }
                    }
                });
            }
            if (path == ApiRoutes.InboundReceiptFast)
            {
                fastPayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { id = "in-fast", code = "I-2612-088" } });
            }
            if (path == ApiRoutes.InboundReceipt)
            {
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } });
            }
            if (path == ApiRoutes.MaterialPage)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[]
                        {
                            new { id = "m1", name = "无缝管", model = "DN50", specification = "Sch40", unit = "吨" }
                        }
                    }
                });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() });
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService
        {
            PickedMaterials = [new MaterialItem { Id = "m1", Name = "无缝管", Model = "DN50", Unit = "吨" }]
        };
        var vm = new InboundFastViewModel(apiClient, dialogs);
        string? createdCode = null;
        vm.SavedSucceeded += c => createdCode = c;

        await vm.InitializeAsync();
        vm.SelectedSupplier = vm.Suppliers[0];
        Assert.False(vm.HeaderTaxIncluded); // 从供应商默认 tax_excluded 自动同步
        Assert.Equal("ent-2", vm.SelectedOperatingEntity?.Id);

        vm.MaterialSearch.FilterModel = "DN50";
        await vm.MaterialSearch.SearchCommand.ExecuteAsync(null);
        Assert.Single(vm.MaterialSearch.Items);
        vm.MaterialSearch.ToggleItemCommand.Execute(vm.MaterialSearch.Items[0]);
        Assert.Single(vm.Lines);
        Assert.Equal(0m, vm.Lines[0].Price);
        Assert.Equal(string.Empty, vm.Lines[0].PriceText);
        vm.Lines[0].Quantity = 2m;

        // 进入第 3 步或非手动调用均不自动预填单价
        vm.GoStepCommand.Execute("2");
        await vm.FetchReferencePricesAsync(manual: false);
        Assert.Equal(0m, vm.Lines[0].Price);
        Assert.Equal(string.Empty, vm.Lines[0].PriceText);

        // 用户主动点击「一键带入往来参考价」后才回填
        await vm.FetchReferencePricesManualCommand.ExecuteAsync(null);
        Assert.Equal(3850.5m, vm.Lines[0].Price);
        Assert.Equal("3850.5", vm.Lines[0].PriceText);
        Assert.True(vm.Lines[0].TaxIncluded); // 参考价携带 tax_included
        Assert.Equal(7701.0m, vm.TotalAmount);
        Assert.Equal(7701.0m, vm.TaxableAmount);

        vm.SelectedCarrier = vm.Carriers.First(c => c.Id == "car-1");
        vm.CarrierCostText = "180";
        await vm.SubmitAsync();

        Assert.Equal("I-2612-088", createdCode);
        Assert.NotNull(fastPayload);
        using var doc = JsonDocument.Parse(fastPayload!);
        Assert.Equal("sup-2", doc.RootElement.GetProperty("supplier_id").GetString());
        Assert.Equal("car-1", doc.RootElement.GetProperty("carrier_id").GetString());
        Assert.Equal(180m, doc.RootElement.GetProperty("carrier_cost").GetDecimal());
        Assert.Equal(3850.5m, doc.RootElement.GetProperty("materials")[0].GetProperty("price").GetDecimal());
    }

    [Fact]
    public async Task InboundFinanceApproveReviseAndCorrectSubmitExpectedContracts()
    {
        string? approvePayload = null;
        string? rejectPayload = null;
        string? revisePayload = null;
        string? correctPayload = null;

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.OperatingEntityOptions)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[] { new { id = "ent-1", name = "双喜机械", short_name = "双喜", is_default = true, status = "active" } }
                });
            }
            if (path == ApiRoutes.CarrierPage)
            {
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } });
            }
            if (path == ApiRoutes.SupplierList)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { total = 1, list = new[] { new { id = "sup-1", name = "华东钢材", code = "S001", operating_entity_id = "ent-1", default_tax_mode = "tax_included" } } }
                });
            }
            if (path == ApiRoutes.CustomerList)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { total = 1, list = new[] { new { id = "cus-1", name = "正时客户", code = "C001", operating_entity_id = "ent-1", default_tax_mode = "tax_included" } } }
                });
            }
            if (path == ApiRoutes.InboundReceiptLatestPrices)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[] { new { material_id = "m1", price = 15.5m, tax_mode = "tax_included", last_date = 1796500000L, avg_quantity = 20m } }
                });
            }
            if (path == ApiRoutes.InboundReceiptFinanceApprove)
            {
                approvePayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            if (path == ApiRoutes.InboundReceiptFinanceReject)
            {
                rejectPayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            if (path == ApiRoutes.InboundReceiptRevise)
            {
                revisePayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            if (path == ApiRoutes.InboundReceiptCorrect)
            {
                correctPayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService { ConfirmResult = true, PromptTextResult = "送货单照片缺页" };

        var receipt = new InboundReceiptItem
        {
            Id = "in-1",
            Code = "I-2612-010",
            RevisionNo = 2,
            Type = InboundTypes.Purchase,
            SupplierId = "sup-1",
            SupplierName = "华东钢材",
            OperatingEntityId = "ent-1",
            TaxMode = TaxModes.Included,
            Materials =
            [
                new InboundMaterialItem { Index = 1, Id = "m1", Name = "法兰", Model = "F100", Unit = "件", Quantity = 10m, Price = 0m, TaxMode = TaxModes.Included }
            ]
        };

        // 1. 核价入账 + 退回待改（不预填参考单价，由用户自行选择或填写）
        var approveVm = new InboundFinanceApproveViewModel(apiClient, dialogs, receipt);
        await approveVm.InitializeAsync();
        Assert.Equal(0m, approveVm.Lines[0].Price);
        Assert.Equal(string.Empty, approveVm.Lines[0].PriceText);
        Assert.Equal(15.5m, approveVm.Lines[0].RefPrice?.Price);
        Assert.Equal(0m, approveVm.TotalMaterialAmount);

        approveVm.Lines[0].SetPrice(15.5m);
        Assert.Equal(15.5m, approveVm.Lines[0].Price);
        Assert.Equal("15.5", approveVm.Lines[0].PriceText);
        Assert.Equal(155.0m, approveVm.TotalMaterialAmount);
        await approveVm.ApproveAsync();
        Assert.NotNull(approvePayload);
        using (var doc = JsonDocument.Parse(approvePayload!))
        {
            Assert.Equal("in-1", doc.RootElement.GetProperty("id").GetString());
            Assert.Equal(15.5m, doc.RootElement.GetProperty("materials")[0].GetProperty("price").GetDecimal());
        }

        await approveVm.RejectAsync();
        Assert.NotNull(rejectPayload);
        using (var doc = JsonDocument.Parse(rejectPayload!))
        {
            Assert.Equal("送货单照片缺页", doc.RootElement.GetProperty("reason").GetString());
        }

        // 2. 调价与计税修正
        var reviseVm = new InboundReviseViewModel(apiClient, receipt);
        reviseVm.Lines[0].Price = 18.25m;
        reviseVm.Lines[0].TaxIncluded = false;
        reviseVm.Reason = "供应商最终对账价";
        Assert.Equal(182.5m, reviseVm.TotalAmount);
        Assert.Equal(0m, reviseVm.TaxableAmount);
        await reviseVm.SubmitAsync();
        Assert.NotNull(revisePayload);
        using (var doc = JsonDocument.Parse(revisePayload!))
        {
            Assert.Equal("供应商最终对账价", doc.RootElement.GetProperty("reason").GetString());
            Assert.Equal(TaxModes.Excluded, doc.RootElement.GetProperty("materials")[0].GetProperty("tax_mode").GetString());
        }

        // 3. 原单修正（必填原因校检 + 切换为退货入库）
        var correctVm = new InboundCorrectViewModel(apiClient, dialogs, receipt);
        await correctVm.InitializeAsync();
        await correctVm.SubmitAsync();
        Assert.True(correctVm.HasError); // 缺少修正原因

        correctVm.SelectedType = InboundTypes.Return;
        correctVm.SelectedCustomer = correctVm.Customers[0];
        correctVm.Reason = "原单类型误选为采购";
        await correctVm.SubmitAsync();
        Assert.False(correctVm.HasError);
        Assert.NotNull(correctPayload);
        using (var doc = JsonDocument.Parse(correctPayload!))
        {
            Assert.Equal("退货入库", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("cus-1", doc.RootElement.GetProperty("customer_id").GetString());
            Assert.Equal("原单类型误选为采购", doc.RootElement.GetProperty("reason").GetString());
        }
    }

    [Fact]
    public async Task InboundRemoveViewModelClearsTokenOn409AndNeverAutoRetries()
    {
        var previewCalls = 0;
        var deleteCalls = 0;
        var deleteMode = "409";

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.InboundReceiptRemovePreview)
            {
                previewCalls++;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        id = "in-del-1",
                        code = "I-2612-099",
                        type = "采购入库",
                        status = "已入库",
                        finance_status = "approved",
                        partner_type = "supplier",
                        partner_name = "华东钢材",
                        allowed = true,
                        preview_token = new string(previewCalls == 1 ? 'a' : 'b', 64),
                        transaction_count = 1,
                        ledger_impact = 2000m,
                        balance_before = 5000m,
                        balance_after = 3000m
                    }
                }));
            }
            if (path == ApiRoutes.InboundReceipt && req.Method == HttpMethod.Delete)
            {
                deleteCalls++;
                if (deleteMode == "409")
                {
                    return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 409, msg = "数据已变更" }));
                }
                if (deleteMode == "network")
                {
                    throw new HttpRequestException("connection reset");
                }
                Assert.Contains(new string('b', 64), req.RequestUri.Query);
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "删除成功" }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var vm = new InboundRemoveViewModel(apiClient, "in-del-1", "I-2612-099");
        var removed = false;
        vm.RemovedSucceeded += () => removed = true;

        await vm.RefreshPreviewAsync();
        Assert.True(vm.CanSubmit);
        Assert.Equal("供应商应付余额", vm.BalanceLabel);

        // 409 冲突必须立即作废 token 且禁止重复提交
        await vm.ConfirmRemoveAsync();
        Assert.False(removed);
        Assert.Null(vm.Preview);
        Assert.False(vm.CanSubmit);
        Assert.Equal(1, deleteCalls);

        // 重新预览拿到新 token -> 模拟网络异常（绝不自动重试且清空 token）
        deleteMode = "network";
        await vm.RefreshPreviewAsync();
        Assert.True(vm.CanSubmit);
        await vm.ConfirmRemoveAsync();
        Assert.False(removed);
        Assert.Null(vm.Preview);
        Assert.Equal(2, deleteCalls);

        // 重新预览 -> 成功删除
        deleteMode = "ok";
        await vm.RefreshPreviewAsync();
        await vm.ConfirmRemoveAsync();
        Assert.True(removed);
        Assert.Equal(3, deleteCalls);
    }

    [Fact]
    public async Task InboundReportBuilderAndViewModelEnforceDualDirectionPriceIsolationExcelAndPrint()
    {
        var records = new List<InboundSummaryRecord>
        {
            new()
            {
                Code = "I-2612-001", Type = InboundTypes.Purchase, PartnerName = "华东钢材",
                OperatingEntityName = "诸城市双喜机械有限公司", ReceivingDate = 1796500000L,
                MaterialId = "m1", Index = 1, Name = "圆钢", Model = "Φ20", Specification = "Q235", Unit = "吨",
                Quantity = 10m, Price = 4000m, TaxMode = TaxModes.Included, BillableAmount = 40000m
            },
            new()
            {
                Code = "I-2612-002", Type = InboundTypes.Outsourcing, PartnerName = "华东钢材",
                OperatingEntityName = "诸城市双喜机械有限公司", ReceivingDate = 1796600000L,
                MaterialId = "m1", Index = 1, Name = "圆钢", Model = "Φ20", Specification = "Q235", Unit = "吨",
                Quantity = 5m, Price = 3800m, TaxMode = TaxModes.Excluded, BillableAmount = 0m
            }
        };

        var snap = InboundReportBuilder.Analyze(records);
        Assert.Equal(2, snap.OrderCount);
        Assert.Equal(1, snap.MaterialKindCount);
        Assert.Equal(15m, snap.TotalQuantity);
        Assert.Equal(59000m, snap.TotalAmount);
        Assert.Equal(40000m, snap.TotalBillableAmount);

        // 1. 有价格权限：15 列 Excel + 13 列 A4 横向打印并成功 GDI+ 渲染
        var pricedSheet = InboundReportBuilder.BuildExcelSheet(
            snap, InboundReportSide.Supplier, InboundReportViewMode.ByMaterial,
            "诸城市双喜机械有限公司", "华东钢材", "", "2026-12-01", "2026-12-25", canViewPrice: true);
        Assert.Equal(15, pricedSheet.Headers.Count);
        Assert.Contains("入开票池金额", pricedSheet.Headers);

        var tempPriced = Path.Combine(Path.GetTempPath(), $"wms_in_priced_{Guid.NewGuid():N}.xlsx");
        var tempUnpriced = Path.Combine(Path.GetTempPath(), $"wms_in_unpriced_{Guid.NewGuid():N}.xlsx");
        try
        {
            var exporter = new ClosedXmlReportExporter();
            exporter.ExportWorkbook(tempPriced, [pricedSheet]);
            using (var wb = new XLWorkbook(tempPriced))
            {
                var ws = wb.Worksheet("按物料导出");
                Assert.Equal("单价", ws.Cell(3, 9).GetString());
                Assert.Equal("入开票池金额", ws.Cell(3, 15).GetString());
                Assert.Equal(59000d, ws.Cell(6, 14).GetDouble(), 3);
                Assert.Equal(40000d, ws.Cell(6, 15).GetDouble(), 3);
            }

            // 2. 无价格权限（仓管视角）：严格隔离，Excel 仅 10 列、无单价/金额/票池
            var unpricedSheet = InboundReportBuilder.BuildExcelSheet(
                snap, InboundReportSide.Supplier, InboundReportViewMode.ByOrder,
                "诸城市双喜机械有限公司", "华东钢材", "", "2026-12-01", "2026-12-25", canViewPrice: false);
            Assert.Equal(10, unpricedSheet.Headers.Count);
            Assert.DoesNotContain("单价", unpricedSheet.Headers);
            Assert.DoesNotContain("金额", unpricedSheet.Headers);

            exporter.ExportWorkbook(tempUnpriced, [unpricedSheet]);
            using (var wb = new XLWorkbook(tempUnpriced))
            {
                var ws = wb.Worksheet("按单据导出");
                Assert.Equal("小计数量", ws.Cell(3, 10).GetString());
                Assert.Equal(15d, ws.Cell(6, 10).GetDouble(), 3);
            }
        }
        finally
        {
            if (File.Exists(tempPriced)) File.Delete(tempPriced);
            if (File.Exists(tempUnpriced)) File.Delete(tempUnpriced);
        }

        // 3. A4 横向打印计划与 GDI+ 渲染同时支持 13 列有价版与 9 列无价版
        var pricedPrintDoc = InboundReportBuilder.BuildPrintDocument(
            snap, InboundReportSide.Supplier, InboundReportViewMode.ByMaterial,
            "诸城市双喜机械有限公司", "华东钢材", "", "2026-12-01", "2026-12-25", canViewPrice: true);
        Assert.Equal(13, pricedPrintDoc.Columns.Count);
        Assert.NotEmpty(pricedPrintDoc.TotalAmountText);
        var pricedPlan = ReportPrintPlanner.BuildPlan(pricedPrintDoc, rowsPerPage: 22);
        var pricedBgra = ReportA4LandscapePrintEngine.RenderPreviewBgra(pricedPrintDoc, pricedPlan, 0, dpi: 96);
        Assert.True(pricedBgra.Width > pricedBgra.Height);

        var unpricedPrintDoc = InboundReportBuilder.BuildPrintDocument(
            snap, InboundReportSide.Customer, InboundReportViewMode.ByOrder,
            "诸城市双喜机械有限公司", "测试客户", "退货入库", "2026-12-01", "2026-12-25", canViewPrice: false);
        Assert.Equal(9, unpricedPrintDoc.Columns.Count);
        Assert.Equal(string.Empty, unpricedPrintDoc.TotalAmountText);
        var unpricedPlan = ReportPrintPlanner.BuildPlan(unpricedPrintDoc, rowsPerPage: 22);
        var unpricedBgra = ReportA4LandscapePrintEngine.RenderPreviewBgra(unpricedPrintDoc, unpricedPlan, 0, dpi: 96);
        Assert.True(unpricedBgra.Width > unpricedBgra.Height);

        // 4. InboundReportViewModel 端到端查询与切换退货方向
        var lastSideQuery = string.Empty;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.SupplierList || path == ApiRoutes.CustomerList)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
            }
            if (path == ApiRoutes.OperatingEntityOptions)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
            }
            if (path == ApiRoutes.InboundReceiptSummary)
            {
                lastSideQuery = req.RequestUri.Query;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = records }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService();
        var session = new UserSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Login = new LoginData { Name = "仓库员", Mobile = "13800000001", Token = "t" },
            Profile = new UserProfile { Name = "仓库员", CompanyName = "双喜机械" },
            Permissions = new AccountPermissions { Buttons = [new ButtonPermission { Perms = PermissionCodes.InboundList }] }
        };

        using var vm = new InboundReportViewModel(apiClient, session, dialogs, new ClosedXmlReportExporter(), (_, _) => { });
        Assert.False(vm.CanViewPrice);
        await vm.OnNavigatedToAsync(new NavigationRequest(RoutePaths.InboundReport));
        await vm.SearchAsync();
        Assert.Contains("side=supplier", lastSideQuery);
        Assert.Equal(2, vm.DisplayRows.Count);
        Assert.Equal(string.Empty, vm.DisplayRows[0].PriceText); // 无价格权限严格隔离

        vm.SwitchSideCommand.Execute("customer");
        Assert.True(vm.IsCustomerSide);
        await vm.SearchAsync();
        Assert.Contains("side=customer", lastSideQuery);
    }

    [Fact]
    public async Task InboundListViewModelAndMainViewModelRouteNavigationWorkEndToEnd()
    {
        var capturedQueries = new List<string>();
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.InboundReceipt)
            {
                capturedQueries.Add(req.RequestUri.Query);
                var isBadge = req.RequestUri.Query.Contains("pending_finance=1");
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = isBadge ? 3 : 2,
                        list = new object[]
                        {
                            new
                            {
                                id = "in-1", code = "I-2612-001", status = "已入库", type = "采购入库",
                                supplier_id = "sup-1", supplier_name = "华东钢材",
                                finance_status = "pending_review", total_amount = 0m, revision_no = 1,
                                materials = new[] { new { index = 1, id = "m1", name = "圆钢", model = "Φ20", unit = "吨", quantity = 5m, price = 0m } }
                            },
                            new
                            {
                                id = "in-2", code = "I-2612-002", status = "已入库", type = "采购入库",
                                supplier_id = "sup-1", supplier_name = "华东钢材",
                                finance_status = "approved", total_amount = 12000m, taxable_amount = 12000m,
                                lock_flags = new[] { "invoiced" }, has_legacy_records = true,
                                materials = new[] { new { index = 1, id = "m1", name = "圆钢", model = "Φ20", unit = "吨", quantity = 3m, price = 4000m } }
                            }
                        }
                    }
                }));
            }
            if (path == ApiRoutes.SupplierList || path == ApiRoutes.CustomerList || path == ApiRoutes.OutboundPage)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var sessionManager = new SessionManager(apiClient, new InMemoryConfigStore(), new InMemorySessionStore());
        var dialogs = new FakeDialogService();

        var financeSession = new UserSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Login = new LoginData { Name = "财务", Mobile = "13800002222", Token = "t" },
            Profile = new UserProfile { Name = "财务", CompanyName = "双喜机械" },
            Permissions = new AccountPermissions
            {
                Buttons =
                [
                    new ButtonPermission { Perms = PermissionCodes.InboundList },
                    new ButtonPermission { Perms = PermissionCodes.InboundAdd },
                    new ButtonPermission { Perms = PermissionCodes.InboundFast },
                    new ButtonPermission { Perms = PermissionCodes.InboundFinanceApprove },
                    new ButtonPermission { Perms = PermissionCodes.InboundRevise },
                    new ButtonPermission { Perms = PermissionCodes.InboundDelete }
                ]
            }
        };

        using var mainVm = new MainViewModel(financeSession, sessionManager, apiClient, new OutboundWorkflowService(apiClient), dialogs);
        await mainVm.NavigateToRouteAsync(RoutePaths.InboundReceipt);
        Assert.IsType<InboundListViewModel>(mainVm.CurrentViewModel);

        var listVm = mainVm.InboundListVm;
        await Task.Delay(30);
        Assert.Equal(2, listVm.Receipts.Count);
        Assert.Equal(3, listVm.PendingFinanceCount);
        Assert.Contains("待财务核价 (3)", listVm.PendingFinanceTabLabel);

        // 第一张待核价单：显示 修改 + 核价入账 + 锁定 + 删除，不显示 调价/原单修正（且逐单纸单模型自带内嵌明细与逐单按钮）
        var pendingVoucher = listVm.Receipts[0];
        listVm.SelectedRow = pendingVoucher;
        Assert.True(listVm.ShowEditButton);
        Assert.True(listVm.ShowFinanceApproveButton);
        Assert.False(listVm.ShowReviseButton);
        Assert.False(listVm.ShowCorrectButton);
        Assert.True(listVm.ShowLockButton);
        Assert.True(listVm.ShowDeleteButton);

        Assert.True(pendingVoucher.ShowEditButton);
        Assert.True(pendingVoucher.ShowFinanceApproveButton);
        Assert.False(pendingVoucher.ShowReviseButton);
        Assert.False(pendingVoucher.ShowCorrectButton);
        Assert.True(pendingVoucher.ShowLockButton);
        Assert.True(pendingVoucher.ShowDeleteButton);
        Assert.Single(pendingVoucher.MaterialRows);
        Assert.Equal("待核价", pendingVoucher.MaterialRows[0].PriceText);
        Assert.Equal("待核价", pendingVoucher.TotalAmountCurrencyText);
        Assert.Equal("待财务核价", pendingVoucher.StampText);

        // 第二张已锁定 + 历史分批旧单：显示 解锁 + 历史批次，禁止 调价/原单修正/删除
        var lockedVoucher = listVm.Receipts[1];
        listVm.SelectedRow = lockedVoucher;
        Assert.False(listVm.ShowEditButton);
        Assert.False(listVm.ShowFinanceApproveButton);
        Assert.False(listVm.ShowReviseButton);
        Assert.False(listVm.ShowCorrectButton);
        Assert.False(listVm.ShowLockButton);
        Assert.True(listVm.ShowUnlockButton);
        Assert.True(listVm.ShowRecordButton);
        Assert.False(listVm.ShowDeleteButton);

        Assert.False(lockedVoucher.ShowEditButton);
        Assert.False(lockedVoucher.ShowFinanceApproveButton);
        Assert.False(lockedVoucher.ShowReviseButton);
        Assert.False(lockedVoucher.ShowCorrectButton);
        Assert.False(lockedVoucher.ShowLockButton);
        Assert.True(lockedVoucher.ShowUnlockButton);
        Assert.True(lockedVoucher.ShowRecordButton);
        Assert.False(lockedVoucher.ShowDeleteButton);
        Assert.Single(lockedVoucher.MaterialRows);
        Assert.Equal("¥12,000.000", lockedVoucher.TotalAmountCurrencyText);
        Assert.Contains("壹万贰仟元整", lockedVoucher.ChineseUpperText);
        Assert.Contains(lockedVoucher.ToolbarFlags, f => f.Text == "已开票");
        Assert.Contains(lockedVoucher.ToolbarFlags, f => f.Text == "历史分批旧单");

        // 切到入库报表路由（DisposeOnLeave）
        await mainVm.NavigateToRouteAsync(RoutePaths.InboundReport);
        Assert.IsType<InboundReportViewModel>(mainVm.CurrentViewModel);
        Assert.Equal("入库报表", mainVm.CurrentPageTitle);
    }
}
