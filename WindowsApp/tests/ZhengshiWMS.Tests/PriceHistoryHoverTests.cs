using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Xunit;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Modules.Inbound;
using ZhengshiWMS.App.Modules.Outbound;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Tests;

public sealed class PriceHistoryHoverTests
{
    [Fact]
    public async Task WmsApiClientGetInboundPriceHistorySendsExpectedQueryAndDeserializes()
    {
        Uri? capturedUri = null;
        HttpMethod? capturedMethod = null;

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            capturedMethod = req.Method;
            capturedUri = req.RequestUri;
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
            {
                code = 200,
                msg = "成功",
                data = new[]
                {
                    new
                    {
                        price = 18.755m,
                        since = 1797000000L,
                        partner_id = "65f000000000000000000011",
                        partner_name = "诸城市华泰机械有限公司",
                        source_type = "supplier_history",
                        tax_mode = "tax_included",
                        order_code = "I-2612-001",
                        can_delete = false
                    }
                }
            }));
        });

        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        var items = await client.GetInboundPriceHistoryAsync(
            InboundTypes.Purchase,
            "65f000000000000000000022",
            "65f000000000000000000011",
            null);

        Assert.Equal(HttpMethod.Get, capturedMethod);
        Assert.NotNull(capturedUri);
        Assert.Equal(ApiRoutes.InboundReceiptPriceHistory, capturedUri!.AbsolutePath);
        Assert.Contains("material_id=65f000000000000000000022", capturedUri.Query);
        Assert.Contains("supplier_id=65f000000000000000000011", capturedUri.Query);
        Assert.DoesNotContain("customer_id=", capturedUri.Query);

        var item = Assert.Single(items);
        Assert.Equal(18.755m, item.Price);
        Assert.Equal("supplier_history", item.SourceType);
        Assert.Equal("I-2612-001", item.OrderCode);
        Assert.False(item.CanDelete);

        var tag = PriceHistoryTagItem.FromInboundPrice(item);
        Assert.False(tag.IsQuote);
        Assert.False(tag.CanDelete);
        Assert.Contains("¥18.755", tag.DisplayText);
        Assert.Contains("(华泰)", tag.DisplayText);
        Assert.Contains("含税", tag.DisplayText);
        Assert.Contains("I-2612-001", tag.ToolTipText);
    }

    [Fact]
    public void PriceHistoryTagItemEnforcesQuoteAndCustomerDeleteRules()
    {
        var quote = PriceHistoryTagItem.FromMaterialPrice(new MaterialPriceItem
        {
            Price = 12.5m,
            Since = 1797000000L,
            CustomerId = "cus-1",
            CustomerName = "诸城市双喜机械有限公司",
            SourceType = "material_quote",
            SourceValid = true
        });
        Assert.True(quote.IsQuote);
        Assert.False(quote.CanDelete);
        Assert.StartsWith("[报价定价] ¥12.500", quote.DisplayText);

        var deal = PriceHistoryTagItem.FromMaterialPrice(new MaterialPriceItem
        {
            Price = 11.2m,
            Since = 1797000000L,
            CustomerId = "cus-1",
            CustomerName = "诸城市双喜机械有限公司",
            SourceType = "outbound",
            SourceValid = true
        });
        Assert.False(deal.IsQuote);
        Assert.True(deal.CanDelete);
        Assert.Contains("(双喜)", deal.DisplayText);

        var noCustomer = PriceHistoryTagItem.FromMaterialPrice(new MaterialPriceItem
        {
            Price = 9.0m,
            Since = 1797000000L,
            CustomerId = "",
            SourceType = "manual",
            SourceValid = true
        });
        Assert.False(noCustomer.CanDelete);

        // Even if backend returns can_delete=true on a quote, client never allows deleting quote tags
        var forcedQuote = PriceHistoryTagItem.FromInboundPrice(new InboundPriceHistoryItem
        {
            Price = 20m,
            Since = 1797000000L,
            PartnerId = "cus-1",
            SourceType = "material_quote",
            CanDelete = true
        });
        Assert.True(forcedQuote.IsQuote);
        Assert.False(forcedQuote.CanDelete);
    }

    [Fact]
    public async Task FastReceiptViewModelHoverPriceLoadApplyAndDeleteWorkEndToEnd()
    {
        var deletedRequests = new List<string>();
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.MaterialPrices && req.Method == HttpMethod.Get)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { price = 15.5m, since = 1797000100L, customer_id = "cus-1", customer_name = "双喜机械", source_type = "outbound", source_valid = true },
                        new { price = 16.0m, since = 1797000200L, customer_id = "cus-1", customer_name = "双喜机械", source_type = "material_quote", source_valid = true },
                        new { price = 99.0m, since = 1797000300L, customer_id = "cus-1", customer_name = "双喜机械", source_type = "outbound", source_valid = false }
                    }
                }));
            }
            if (path == ApiRoutes.MaterialPrices && req.Method == HttpMethod.Delete)
            {
                deletedRequests.Add(req.RequestUri.Query);
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "删除成功" }));
            }
            if (path == ApiRoutes.MaterialLatestPrices)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService { ConfirmResult = false };
        var workflow = new OutboundWorkflowService(apiClient);
        using var vm = new FastReceiptViewModel(apiClient, workflow, dialogs, _ => { }, (_, _) => { });

        vm.SelectedCustomer = new CustomerItem { Id = "cus-1", Name = "双喜机械" };
        var line = new FastReceiptLineItem
        {
            MaterialId = "mat-1",
            Name = "法兰螺栓",
            Model = "M12",
            Unit = "个",
            Quantity = 10m
        };
        vm.Lines.Add(line);

        var tags = await vm.LoadLinePriceHistoryAsync(line);
        Assert.Equal(2, tags.Count); // invalid price filtered out
        Assert.Equal(16.0m, tags[0].Price);
        Assert.False(tags[0].CanDelete);
        Assert.Equal(15.5m, tags[1].Price);
        Assert.True(tags[1].CanDelete);

        // Selecting tag overwrites invalid input text even when numeric price previously matched
        line.Price = 15.5m;
        line.PriceText = "invalid";
        Assert.True(line.HasInvalidPrice);
        vm.ApplyHistoricalPrice(line, tags[1]);
        Assert.False(line.HasInvalidPrice);
        Assert.Equal(15.5m, line.Price);
        Assert.Equal("15.5", line.PriceText);
        Assert.Equal(155m, vm.TotalAmount);

        // Quote tag cannot be deleted
        Assert.False(await vm.DeleteHistoricalPriceAsync(line, tags[0]));
        Assert.Empty(deletedRequests);

        // Cancel confirmation does not delete
        dialogs.ConfirmResult = false;
        Assert.False(await vm.DeleteHistoricalPriceAsync(line, tags[1]));
        Assert.Empty(deletedRequests);

        // Confirm deletes via DELETE /material/price
        dialogs.ConfirmResult = true;
        Assert.True(await vm.DeleteHistoricalPriceAsync(line, tags[1]));
        var query = Assert.Single(deletedRequests);
        Assert.Contains("id=mat-1", query);
        Assert.Contains("customer_id=cus-1", query);
        Assert.Contains("price=15.5", query);
    }

    [Fact]
    public async Task OutboundFinanceApproveAndReviseSupportHoverPriceApplyAndDelete()
    {
        var deletedCount = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.MaterialPrices && req.Method == HttpMethod.Get)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { price = 8.4m, since = 1797000100L, customer_id = "cus-2", customer_name = "正时", source_type = "outbound", source_valid = true }
                    }
                }));
            }
            if (path == ApiRoutes.MaterialPrices && req.Method == HttpMethod.Delete)
            {
                deletedCount++;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var order = new OutboundOrderItem
        {
            Id = "ord-2",
            Code = "D-20261225-001",
            Status = OutboundStatuses.Signed,
            Type = OutboundTypes.Sale,
            CustomerId = "cus-2",
            CustomerName = "正时"
        };

        // 1) OutboundFinanceApproveViewModel
        var approveVm = new OutboundFinanceApproveViewModel(apiClient, dialogs, order);
        var approveLine = new FinanceApproveLineVm("m-2", "垫片", "D10", "", "个", 5m, 5m, 0m, true, true, () => true, () => { });
        approveVm.Lines.Add(approveLine);
        var approveTags = await approveVm.LoadLinePriceHistoryAsync(approveLine);
        var approveTag = Assert.Single(approveTags);
        approveVm.ApplyHistoricalPrice(approveLine, approveTag);
        Assert.Equal(8.4m, approveLine.Price);
        Assert.Equal("8.4", approveLine.PriceText);
        Assert.True(await approveVm.DeleteHistoricalPriceAsync(approveLine, approveTag));
        Assert.Equal(1, deletedCount);

        // 2) OutboundReviseViewModel (hover on non-selected line + invalidation event)
        var reviseVm = new OutboundReviseViewModel(apiClient, dialogs, order);
        string? invalidatedMatId = null;
        reviseVm.PriceHistoryInvalidated += mid => invalidatedMatId = mid;
        var reviseLine = new ReviseLineVm(new OutboundOrderMaterial
        {
            Index = 1,
            MaterialId = "m-2",
            Name = "垫片",
            Model = "D10",
            Quantity = 4m,
            Unit = "个",
            Price = 0m
        }, () => { });
        reviseVm.Lines.Add(reviseLine);
        var reviseTags = await reviseVm.LoadLinePriceHistoryAsync(reviseLine);
        var reviseTag = Assert.Single(reviseTags);
        reviseVm.ApplyHistoricalPriceToLine(reviseLine, reviseTag);
        Assert.Equal(8.4m, reviseLine.Price);
        Assert.True(await reviseVm.DeleteHistoricalPriceForLineAsync(reviseLine, reviseTag));
        Assert.Equal("m-2", invalidatedMatId);
        Assert.Equal(2, deletedCount);
    }

    [Fact]
    public async Task InboundFastViewModelHoverPriceSupportsSupplierReadOnlyAndReturnCustomerDelete()
    {
        var deletedQueries = new List<string>();
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.InboundReceiptPriceHistory && req.Method == HttpMethod.Get)
            {
                var isReturn = req.RequestUri.Query.Contains("customer_id=", StringComparison.Ordinal);
                object data = isReturn
                    ? new[]
                    {
                        new { price = 22.5m, since = 1797000200L, partner_id = "cus-9", partner_name = "退货客户A", source_type = "outbound", tax_mode = "", order_code = "", can_delete = true },
                        new { price = 25.0m, since = 1797000300L, partner_id = "cus-9", partner_name = "退货客户A", source_type = "material_quote", tax_mode = "", order_code = "", can_delete = false }
                    }
                    : new[]
                    {
                        new { price = 9.8m, since = 1797000100L, partner_id = "sup-9", partner_name = "供应商A", source_type = "supplier_history", tax_mode = "tax_included", order_code = "I-2612-008", can_delete = false }
                    };
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data }));
            }
            if (path == ApiRoutes.MaterialPrices && req.Method == HttpMethod.Delete)
            {
                deletedQueries.Add(req.RequestUri.Query);
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var vm = new InboundFastViewModel(apiClient, dialogs);

        // Supplier mode (采购入库): load + select works, delete is blocked
        vm.SelectedType = InboundTypes.Purchase;
        vm.SelectedSupplier = new SupplierItem { Id = "sup-9", Name = "供应商A" };
        var line = new FastInboundLineVm("mat-9", "紧固件", "M16", "", "箱", 5m, 0m, true, () => { });
        vm.Lines.Add(line);

        var supTags = await vm.LoadLinePriceHistoryAsync(line);
        var supTag = Assert.Single(supTags);
        Assert.False(supTag.CanDelete);
        vm.ApplyHistoricalPrice(line, supTag);
        Assert.Equal(9.8m, line.Price);
        Assert.False(await vm.DeleteHistoricalPriceAsync(line, supTag));
        Assert.Empty(deletedQueries);

        // Return mode (退货入库): non-quote customer price tag can be deleted with confirmation
        vm.SelectedType = InboundTypes.Return;
        vm.SelectedCustomer = new CustomerItem { Id = "cus-9", Name = "退货客户A" };
        var retTags = await vm.LoadLinePriceHistoryAsync(line);
        Assert.Equal(2, retTags.Count);
        var deletableTag = Assert.Single(retTags, t => t.CanDelete);
        var quoteTag = Assert.Single(retTags, t => t.IsQuote);
        Assert.False(quoteTag.CanDelete);

        vm.ApplyHistoricalPrice(line, quoteTag);
        Assert.Equal(25.0m, line.Price);

        Assert.False(await vm.DeleteHistoricalPriceAsync(line, quoteTag));
        Assert.True(await vm.DeleteHistoricalPriceAsync(line, deletableTag));
        var delQuery = Assert.Single(deletedQueries);
        Assert.Contains("id=mat-9", delQuery);
        Assert.Contains("customer_id=cus-9", delQuery);
        Assert.Contains("price=22.5", delQuery);
    }

    [Fact]
    public async Task InboundApproveAndReviseSupportHoverSelectAndLeaveUnpricedInputsEmpty()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.InboundReceiptPriceHistory && req.Method == HttpMethod.Get)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { price = 18.6m, since = 1797000100L, partner_id = "sup-3", partner_name = "测试供应商", source_type = "supplier_history", tax_mode = "tax_included", order_code = "I-2612-003", can_delete = false }
                    }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService();
        var receipt = new InboundReceiptItem
        {
            Id = "in-3",
            Code = "I-2612-003",
            Type = InboundTypes.Purchase,
            SupplierId = "sup-3",
            SupplierName = "测试供应商",
            TaxMode = TaxModes.Included,
            Materials =
            [
                new InboundMaterialItem { Index = 1, Id = "m-unpriced", Name = "未定价螺丝", Model = "M8", Unit = "个", Quantity = 10m, Price = 0m },
                new InboundMaterialItem { Index = 2, Id = "m-priced", Name = "已定价螺母", Model = "M8", Unit = "个", Quantity = 10m, Price = 2.5m }
            ]
        };

        var approveVm = new InboundFinanceApproveViewModel(apiClient, dialogs, receipt);
        await approveVm.InitializeAsync();
        Assert.Equal(string.Empty, approveVm.Lines[0].PriceText);
        Assert.Equal("2.5", approveVm.Lines[1].PriceText);

        var approveTags = await approveVm.LoadLinePriceHistoryAsync(approveVm.Lines[0]);
        approveVm.ApplyHistoricalPrice(approveVm.Lines[0], Assert.Single(approveTags));
        Assert.Equal(18.6m, approveVm.Lines[0].Price);
        Assert.Equal("18.6", approveVm.Lines[0].PriceText);

        var reviseVm = new InboundReviseViewModel(apiClient, receipt);
        Assert.Equal(string.Empty, reviseVm.Lines[0].PriceText);
        Assert.Equal("2.5", reviseVm.Lines[1].PriceText);
        var reviseTags = await reviseVm.LoadLinePriceHistoryAsync(reviseVm.Lines[0]);
        reviseVm.ApplyHistoricalPrice(reviseVm.Lines[0], Assert.Single(reviseTags));
        Assert.Equal(18.6m, reviseVm.Lines[0].Price);
        Assert.Equal("18.6", reviseVm.Lines[0].PriceText);

        // 修正弹窗新增未定价行同样不预填 0
        var outCorrectUnpriced = new CorrectLineVm("m1", "A", "M1", "个", null, 0m, true, () => { });
        var outCorrectPriced = new CorrectLineVm("m2", "B", "M2", "个", 5m, 3.2m, true, () => { });
        var inCorrectUnpriced = new InboundCorrectLineVm("m1", "A", "M1", "个", null, 0m, true, () => { });
        var inCorrectPriced = new InboundCorrectLineVm("m2", "B", "M2", "个", 5m, 4.5m, true, () => { });
        Assert.Equal(string.Empty, outCorrectUnpriced.PriceText);
        Assert.Equal("3.2", outCorrectPriced.PriceText);
        Assert.Equal(string.Empty, inCorrectUnpriced.PriceText);
        Assert.Equal("4.5", inCorrectPriced.PriceText);
    }
}

[Collection(WpfStaCollection.Name)]
public sealed class PriceHistoryHoverPopoverStaTests(WpfStaFixture wpf)
{
    [Fact]
    public void PopoverLoadsCachesSelectsAndClosesBeforeDeleteConfirmation()
    {
        wpf.Run(() =>
        {
            var popover = new PriceHistoryHoverPopover
            {
                HoverOpenDelay = TimeSpan.Zero,
                HoverCloseDelay = TimeSpan.Zero,
                CacheTtl = TimeSpan.FromMinutes(1)
            };
            var target = new TextBox { Width = 100, Height = 30 };
            var loadCalls = 0;
            decimal? selectedPrice = null;
            bool? wasOpenDuringDeleteConfirm = null;

            var items = new List<PriceHistoryTagItem>
            {
                new() { Price = 12.345m, Since = 1797000100L, PartnerId = "c1", PartnerName = "双喜", SourceType = "outbound", CanDelete = true },
                new() { Price = 15.0m, Since = 1797000200L, PartnerId = "c1", PartnerName = "双喜", SourceType = "material_quote", CanDelete = false }
            };

            PriceHistoryHoverRequest MakeReq() => new(
                CacheKey: "outbound:c1:m1",
                Title: "[测试物料] 历史价格：",
                LineContext: "line-1",
                LoadAsync: _ =>
                {
                    loadCalls++;
                    return Task.FromResult<IReadOnlyList<PriceHistoryTagItem>>(items.ToList());
                },
                OnSelect: (_, tag) => selectedPrice = tag.Price,
                OnDeleteAsync: (_, tag) =>
                {
                    // Must already be closed before modal confirmation runs so Win32 Topmost Popup doesn't cover it
                    wasOpenDuringDeleteConfirm = popover.IsOpen;
                    items.RemoveAll(x => x.Price == tag.Price);
                    return Task.FromResult(true);
                });

            // 1) Initial load
            var openTask = popover.OpenAsync(target, MakeReq());
            WpfStaFixture.PumpDispatcher();
            Assert.True(openTask.IsCompletedSuccessfully);
            Assert.True(popover.IsOpen);
            Assert.Equal("loaded", popover.CurrentState);
            Assert.Equal(1, loadCalls);
            Assert.Equal(2, popover.CurrentItems.Count);

            // 2) Select tag applies price and closes
            popover.SelectTag(popover.CurrentItems[0]);
            Assert.Equal(12.345m, selectedPrice);
            Assert.False(popover.IsOpen);

            // 3) Reopen hits cache (loadCalls stays 1)
            var reopenTask = popover.OpenAsync(target, MakeReq());
            WpfStaFixture.PumpDispatcher();
            Assert.True(reopenTask.IsCompletedSuccessfully);
            Assert.True(popover.IsOpen);
            Assert.Equal(1, loadCalls);

            // 4) Delete closes popup before callback and invalidates cache
            var deleteTask = popover.DeleteTagAsync(popover.CurrentItems[0]);
            WpfStaFixture.PumpDispatcher();
            Assert.True(deleteTask.IsCompletedSuccessfully);
            Assert.True(deleteTask.Result);
            Assert.False(wasOpenDuringDeleteConfirm);
            Assert.False(popover.IsOpen);

            // 5) Next open fetches fresh list (loadCalls == 2, only quote remains)
            var afterDeleteTask = popover.OpenAsync(target, MakeReq());
            WpfStaFixture.PumpDispatcher();
            Assert.True(afterDeleteTask.IsCompletedSuccessfully);
            Assert.Equal(2, loadCalls);
            var remaining = Assert.Single(popover.CurrentItems);
            Assert.True(remaining.IsQuote);

            // 6) Empty & error states
            popover.InvalidateCache();
            var emptyTask = popover.OpenAsync(target, new PriceHistoryHoverRequest(
                "empty-key", "空测试", "line-2",
                _ => Task.FromResult<IReadOnlyList<PriceHistoryTagItem>>([]),
                (_, _) => { }, null));
            WpfStaFixture.PumpDispatcher();
            Assert.True(emptyTask.IsCompletedSuccessfully);
            Assert.Equal("empty", popover.CurrentState);

            var errTask = popover.OpenAsync(target, new PriceHistoryHoverRequest(
                "err-key", "异常测试", "line-3",
                _ => Task.FromException<IReadOnlyList<PriceHistoryTagItem>>(new InvalidOperationException("boom")),
                (_, _) => { }, null));
            WpfStaFixture.PumpDispatcher();
            Assert.True(errTask.IsCompletedSuccessfully);
            Assert.Equal("error", popover.CurrentState);

            popover.Close();
            Assert.False(popover.IsOpen);
            Assert.Equal("closed", popover.CurrentState);
        });
    }
}
