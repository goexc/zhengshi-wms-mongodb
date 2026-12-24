using System.Net.Http;
using Xunit;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Tests;

public sealed class RecentCustomersViewModelTests
{
    [Fact]
    public async Task FastDispatchLoadsTop5RecentCustomersAndSelectStaysOnStep0()
    {
        var handler = CreateMockHandler();
        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        client.ConfigureBaseUrl("https://wmsx.example.test");
        client.SetToken("tok");

        var session = new UserSession
        {
            ApiBaseUrl = "https://wmsx.example.test",
            Login = new LoginData { Name = "仓管", Mobile = "13800001111", Token = "tok" },
            Profile = new UserProfile { Name = "仓管" },
            Permissions = new AccountPermissions()
        };

        using var vm = new FastDispatchViewModel(
            client,
            session,
            new FakeDialogService(),
            onSaved: _ => { },
            onCancelled: () => { },
            onNotify: (_, _) => { });

        await vm.EnsureOperatingEntitiesLoadedAsync();
        await vm.ReloadCustomersAsync();
        await vm.LoadRecentCustomersAsync();

        Assert.Equal(5, vm.RecentCustomers.Count);
        Assert.Equal(0, vm.CurrentStep);

        // 即便左侧搜索框里有过滤词，点击右侧高频客户也能正确选中并停留在第一步
        vm.CustomerSearchText = "不存在的筛选词";
        Assert.Empty(vm.FilteredCustomers);

        var target = vm.RecentCustomers[1];
        vm.SelectRecentCustomerCommand.Execute(target);

        Assert.Equal(0, vm.CurrentStep);
        Assert.Equal(target.CustomerId, vm.SelectedCustomer?.Id);
        Assert.Equal("客户二", vm.SelectedCustomerName);
        Assert.Equal("oe-2", vm.SelectedOperatingEntity?.Id);
        Assert.True(target.IsSelected);
        Assert.Single(vm.RecentCustomers, x => x.IsSelected);
    }

    [Fact]
    public async Task FastReceiptSelectsRecentCustomerUpdatesTaxModeAndStaysOnStep0()
    {
        var handler = CreateMockHandler();
        using var http = new HttpClient(handler);
        var client = new WmsApiClient(http);
        client.ConfigureBaseUrl("https://wmsx.example.test");
        client.SetToken("tok");

        using var vm = new FastReceiptViewModel(
            client,
            new OutboundWorkflowService(client),
            new FakeDialogService(),
            onSubmitted: _ => { },
            onNotify: (_, _) => { });

        await vm.ReloadOperatingEntitiesAsync();
        await vm.ReloadCustomersAsync();
        await vm.LoadRecentCustomersAsync();

        Assert.Equal(5, vm.RecentCustomers.Count);
        Assert.Equal(0, vm.CurrentStep);

        var taxExcludedCustomer = vm.RecentCustomers[1];
        vm.SelectRecentCustomerCommand.Execute(taxExcludedCustomer);

        Assert.Equal(0, vm.CurrentStep);
        Assert.Equal(taxExcludedCustomer.CustomerId, vm.SelectedCustomer?.Id);
        Assert.False(vm.HeaderTaxIncluded);
        Assert.Equal("oe-2", vm.SelectedOperatingEntity?.Id);
        Assert.True(taxExcludedCustomer.IsSelected);
        Assert.Single(vm.RecentCustomers, x => x.IsSelected);
    }

    private static StubHttpMessageHandler CreateMockHandler()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.OperatingEntityOptions)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { id = "oe-1", code = "OE1", name = "默认主体", short_name = "默认", is_default = true, status = "active", sort_id = 1 },
                        new { id = "oe-2", code = "OE2", name = "二号主体", short_name = "二号", is_default = false, status = "active", sort_id = 2 }
                    }
                }));
            }
            if (path == ApiRoutes.CustomerList)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 6,
                        list = new[]
                        {
                            new { id = "c1", name = "客户一", code = "C01", status = "活动", default_tax_mode = "tax_included", operating_entity_id = "oe-1", operating_entity_name = "默认主体", operating_entity_short_name = "默认" },
                            new { id = "c2", name = "客户二", code = "C02", status = "活动", default_tax_mode = "tax_excluded", operating_entity_id = "oe-2", operating_entity_name = "二号主体", operating_entity_short_name = "二号" },
                            new { id = "c3", name = "客户三", code = "C03", status = "活动", default_tax_mode = "tax_included", operating_entity_id = "oe-1", operating_entity_name = "默认主体", operating_entity_short_name = "默认" },
                            new { id = "c4", name = "客户四", code = "C04", status = "活动", default_tax_mode = "tax_included", operating_entity_id = "oe-1", operating_entity_name = "默认主体", operating_entity_short_name = "默认" },
                            new { id = "c5", name = "客户五", code = "C05", status = "活动", default_tax_mode = "tax_included", operating_entity_id = "oe-1", operating_entity_name = "默认主体", operating_entity_short_name = "默认" },
                            new { id = "c6", name = "客户六", code = "C06", status = "活动", default_tax_mode = "tax_included", operating_entity_id = "oe-1", operating_entity_name = "默认主体", operating_entity_short_name = "默认" }
                        }
                    }
                }));
            }
            if (path == ApiRoutes.OutboundRecentCustomers)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { customer_id = "c1", customer_name = "客户一", customer_code = "C01", default_tax_mode = "tax_included", operating_entity_id = "oe-1", operating_entity_name = "默认主体", operating_entity_short_name = "默认", order_count = 10, last_created_at = now - 60 },
                        new { customer_id = "c2", customer_name = "客户二", customer_code = "C02", default_tax_mode = "tax_excluded", operating_entity_id = "oe-2", operating_entity_name = "二号主体", operating_entity_short_name = "二号", order_count = 8, last_created_at = now - 120 },
                        new { customer_id = "c3", customer_name = "客户三", customer_code = "C03", default_tax_mode = "tax_included", operating_entity_id = "oe-1", operating_entity_name = "默认主体", operating_entity_short_name = "默认", order_count = 6, last_created_at = now - 180 },
                        new { customer_id = "c4", customer_name = "客户四", customer_code = "C04", default_tax_mode = "tax_included", operating_entity_id = "oe-1", operating_entity_name = "默认主体", operating_entity_short_name = "默认", order_count = 4, last_created_at = now - 240 },
                        new { customer_id = "c5", customer_name = "客户五", customer_code = "C05", default_tax_mode = "tax_included", operating_entity_id = "oe-1", operating_entity_name = "默认主体", operating_entity_short_name = "默认", order_count = 2, last_created_at = now - 300 },
                        new { customer_id = "c6", customer_name = "客户六", customer_code = "C06", default_tax_mode = "tax_included", operating_entity_id = "oe-1", operating_entity_name = "默认主体", operating_entity_short_name = "默认", order_count = 1, last_created_at = now - 360 }
                    }
                }));
            }
            if (path == ApiRoutes.OutboundCustomerMaterials)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
            }
            if (path == ApiRoutes.OutboundPage)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });
    }
}
