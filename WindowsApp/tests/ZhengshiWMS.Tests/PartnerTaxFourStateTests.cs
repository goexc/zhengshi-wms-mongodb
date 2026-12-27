using System.Net.Http;
using System.Text.Json;
using Xunit;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Modules.Inbound;
using ZhengshiWMS.App.Modules.Outbound;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Tests;

public sealed class PartnerTaxFourStateTests
{
    [Fact]
    public void TaxModesFourStateHelpersBehaveAsDesigned()
    {
        Assert.Equal(TaxModes.Unset, TaxModes.NormalizePartnerDefault(null));
        Assert.Equal(TaxModes.Unset, TaxModes.NormalizePartnerDefault(""));
        Assert.Equal(TaxModes.Unset, TaxModes.NormalizePartnerDefault("tax_unset"));
        Assert.Equal(TaxModes.Included, TaxModes.NormalizePartnerDefault("tax_included"));
        Assert.Equal(TaxModes.Excluded, TaxModes.NormalizePartnerDefault("tax_excluded"));
        Assert.Equal(TaxModes.Mixed, TaxModes.NormalizePartnerDefault("tax_mixed"));

        Assert.True(TaxModes.PartnerRequiresExplicitConfirm(TaxModes.Unset));
        Assert.True(TaxModes.PartnerRequiresExplicitConfirm(TaxModes.Mixed));
        Assert.False(TaxModes.PartnerRequiresExplicitConfirm(TaxModes.Included));
        Assert.False(TaxModes.PartnerRequiresExplicitConfirm(TaxModes.Excluded));

        Assert.True(TaxModes.IsExplicitDocumentMode(TaxModes.Included));
        Assert.True(TaxModes.IsExplicitDocumentMode(TaxModes.Excluded));
        Assert.False(TaxModes.IsExplicitDocumentMode(TaxModes.Unset));
        Assert.False(TaxModes.IsExplicitDocumentMode(TaxModes.Mixed));
        Assert.False(TaxModes.IsExplicitDocumentMode(""));
        Assert.Equal("待确认", TaxModes.DocumentLabel(""));
    }

    [Fact]
    public async Task InboundFastRequiresExplicitTaxForUnsetSupplierAndSavesDefaultWhenRequested()
    {
        string? fastPayload = null;
        string? saveTaxPayload = null;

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
                        total = 2,
                        list = new[]
                        {
                            new { id = "sup-unset", name = "未设供应商", code = "S001", default_tax_mode = "tax_unset" },
                            new { id = "sup-mixed", name = "混合供应商", code = "S002", default_tax_mode = "tax_mixed" }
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
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() });
            }
            if (path == ApiRoutes.CarrierPage)
            {
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } });
            }
            if (path == ApiRoutes.InboundReceiptRecentSuppliers || path == ApiRoutes.InboundReceiptPartnerMaterials)
            {
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() });
            }
            if (path == ApiRoutes.InboundReceipt)
            {
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } });
            }
            if (path == ApiRoutes.InboundReceiptFast)
            {
                fastPayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { id = "in-1", code = "I-2612-001" } });
            }
            if (path == ApiRoutes.SupplierDefaultTaxMode)
            {
                saveTaxPayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService
        {
            TaxConfirmDialogResult = TaxConfirmResult.Ok(TaxModes.Mixed)
        };

        var vm = new InboundFastViewModel(apiClient, dialogs, canEditSupplier: true, canEditCustomer: false);
        await vm.InitializeAsync();

        vm.SelectedSupplier = vm.Suppliers.First(s => s.Id == "sup-unset");
        Assert.Equal(string.Empty, vm.HeaderTaxMode);
        Assert.True(vm.NeedsExplicitTaxConfirm);
        Assert.True(vm.ShowTaxUnselectedBanner);

        // 未选含税/未税时拦截提交
        vm.Lines.Add(new FastInboundLineVm("m1", "螺母", "M8", "", "个", 10m, 2m, false, () => { }));
        await vm.SubmitAsync();
        Assert.True(vm.HasError);
        Assert.Null(fastPayload);

        // 显式选择未税后触发二次确认并顺手回写供应商为混合按单确认
        vm.HeaderTaxMode = TaxModes.Excluded;
        Assert.False(vm.ShowTaxUnselectedBanner);
        string? createdCode = null;
        vm.SavedSucceeded += code => createdCode = code;

        await vm.SubmitAsync();
        Assert.Equal("I-2612-001", createdCode);
        Assert.NotNull(dialogs.LastTaxConfirmRequest);
        Assert.Equal(TaxModes.Unset, dialogs.LastTaxConfirmRequest!.PartnerDefaultTaxMode);
        Assert.True(dialogs.LastTaxConfirmRequest.CanSavePartnerDefault);
        Assert.NotNull(fastPayload);
        using (var doc = JsonDocument.Parse(fastPayload!))
        {
            Assert.Equal(TaxModes.Excluded, doc.RootElement.GetProperty("tax_mode").GetString());
        }
        Assert.NotNull(saveTaxPayload);
        using (var saveDoc = JsonDocument.Parse(saveTaxPayload!))
        {
            Assert.Equal("sup-unset", saveDoc.RootElement.GetProperty("id").GetString());
            Assert.Equal(TaxModes.Mixed, saveDoc.RootElement.GetProperty("default_tax_mode").GetString());
        }
    }

    [Fact]
    public async Task OutboundFinanceApproveBlocksUnsetCustomerUntilTaxSelectedThenConfirmsAndSaves()
    {
        string? approvePayload = null;
        string? saveTaxPayload = null;

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.OperatingEntityOptions)
            {
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() });
            }
            if (path == ApiRoutes.OutboundMaterials)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { id = "l1", order_code = "D-20261227-001", material_id = "m1", index = 1, name = "螺栓", model = "M10", unit = "个", quantity = 10m, price = 5m, tax_mode = "" }
                    }
                });
            }
            if (path == ApiRoutes.MaterialLatestPrices)
            {
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() });
            }
            if (path == ApiRoutes.OutboundFinanceApprove)
            {
                approvePayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            if (path == ApiRoutes.CustomerDefaultTaxMode)
            {
                saveTaxPayload = await req.Content!.ReadAsStringAsync();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" });
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService
        {
            TaxConfirmDialogResult = TaxConfirmResult.Ok(TaxModes.Included)
        };

        var order = new OutboundOrderItem
        {
            Id = "o1",
            Code = "D-20261227-001",
            CustomerId = "cus-unset",
            CustomerName = "未设客户",
            Type = OutboundTypes.Sale,
            FinanceStatus = "pending_review",
            TaxMode = "",
            PartnerDefaultTaxMode = TaxModes.Unset,
            RevisionNo = 1
        };

        var vm = new OutboundFinanceApproveViewModel(apiClient, dialogs, order, canEditCustomer: true);
        await vm.InitializeAsync();

        Assert.Equal(string.Empty, vm.HeaderTaxMode);
        Assert.True(vm.ShowTaxUnselectedBanner);

        // 未选含税/未税时阻止核价提交
        await vm.ApproveAsync();
        Assert.True(vm.HasError);
        Assert.Null(approvePayload);

        // 显式选择含税后弹出二次确认并同步客户默认含税
        vm.HeaderTaxMode = TaxModes.Included;
        var approved = false;
        vm.CompletedSucceeded += () => approved = true;
        await vm.ApproveAsync();

        Assert.True(approved);
        Assert.NotNull(dialogs.LastTaxConfirmRequest);
        Assert.Equal(1, dialogs.LastTaxConfirmRequest!.IncludedLineCount);
        Assert.Equal(50m, dialogs.LastTaxConfirmRequest.IncludedAmount);
        Assert.NotNull(approvePayload);
        using (var doc = JsonDocument.Parse(approvePayload!))
        {
            Assert.Equal(TaxModes.Included, doc.RootElement.GetProperty("tax_mode").GetString());
        }
        Assert.NotNull(saveTaxPayload);
        using (var saveDoc = JsonDocument.Parse(saveTaxPayload!))
        {
            Assert.Equal("cus-unset", saveDoc.RootElement.GetProperty("id").GetString());
            Assert.Equal(TaxModes.Included, saveDoc.RootElement.GetProperty("default_tax_mode").GetString());
        }
    }
}
