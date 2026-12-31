using System.Reflection;
using Avalonia.Headless.XUnit;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Acl;
using ZhengshiWMS.Linux.App.Modules.Materials;
using ZhengshiWMS.Linux.App.Modules.Media;
using ZhengshiWMS.Linux.App.Modules.Plan;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.ViewModels;
using ZhengshiWMS.Linux.App.Views;
using ZhengshiWMS.Linux.Infrastructure.Export;
using ZhengshiWMS.Linux.Infrastructure.Storage;

namespace ZhengshiWMS.Linux.Tests;

[Collection("AvaloniaHeadless")]
public sealed class Phase5WorkflowTests
{
    [Fact]
    public void MaterialQuoteEditViewModel_CalculatesDetailedAndSimplePrices_WithDecimalPrecision()
    {
        using var http = new HttpClient();
        var api = new WmsApiClient(http);
        var delivery = new NewCustomerMaterialItem
        {
            Id = "del-1",
            CustomerName = "苏州精工",
            MaterialModel = "M8×25",
            MaterialName = "内六角螺钉",
            FirstDeliveryOrderCode = "CK20261201001"
        };

        var vm = new MaterialQuoteEditViewModel(api, delivery);
        vm.CostItems[0].AmountText = "60";
        vm.CostItems[1].AmountText = "25";
        vm.CostItems[2].AmountText = "10";
        vm.CostItems[3].AmountText = "5"; // 成本合计 100
        vm.ProfitAmountText = "20";       // 税前 120
        vm.TaxRateText = "13";            // 税额 15.6，最终 135.6

        Assert.Equal(100m, vm.TotalCost);
        Assert.Equal(15.6m, vm.TaxAmount);
        Assert.Equal(135.6m, vm.ComputedFinalPrice);

        // 切换至简单报价模式
        vm.SwitchModeCommand.Execute(MaterialQuoteModes.Simple);
        vm.SimplePriceText = "200";
        vm.TaxRateText = "13";
        Assert.Equal(26m, vm.TaxAmount);
        Assert.Equal(226m, vm.ComputedFinalPrice);
    }

    [AvaloniaFact]
    public async Task All25StandardRoutes_AreImplemented_AndPhase5DialogsMountCleanlyInHeadless()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"zhengshi-p5-headless-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            using var http = new HttpClient();
            var apiClient = new WmsApiClient(http);
            var cfgStore = new LinuxJsonAppConfigStore(Path.Combine(tempDir, "cfg.json"));
            var sessStore = new LinuxSessionStore(Path.Combine(tempDir, "sess.dat"), allowSecretService: false);
            var sessionManager = new SessionManager(apiClient, cfgStore, sessStore);
            var workflowService = new OutboundWorkflowService(apiClient);
            var excelExporter = new LinuxExcelReportExporter();
            var clipboard = new FakeClipboardService();
            var dialogs = new FakeDialogService();

            var session = new UserSession
            {
                ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
                Login = new LoginData { Name = "系统管理员", Mobile = "13800138000", CompanyName = "昆山正时精密五金有限公司", Token = "t", Exp = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds() },
                Profile = new UserProfile { Name = "系统管理员", Mobile = "13800138000", CompanyName = "昆山正时精密五金有限公司" },
                Permissions = new AccountPermissions()
            };

            using var mainVm = new MainViewModel(session, sessionManager, apiClient, workflowService, excelExporter, clipboard, dialogs);
            var mainWin = new MainWindow(mainVm, allowMinimizeToTray: false);
            mainWin.Show();

            // 1. 反射读取 RoutePaths 全部 25 个标准路由，断言 100% 已实现（零占位页）且导航渲染不抛异常
            var allRoutes = typeof(RoutePaths)
                .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string))
                .Select(f => (string)f.GetRawConstantValue()!)
                .ToList();

            Assert.Equal(25, allRoutes.Count);
            foreach (var route in allRoutes)
            {
                Assert.True(mainVm.Navigation.IsRouteImplemented(route), $"路由 {route} 尚未注册实现！");
                await mainVm.NavigateToRouteAsync(route, bypassGuard: true);
                Assert.IsNotType<ModuleComingSoonViewModel>(mainVm.CurrentViewModel);
            }

            // 精准验证 Phase 5 的 11 个页面类型
            await mainVm.NavigateToRouteAsync(RoutePaths.MaterialList, bypassGuard: true);
            Assert.IsType<MaterialListViewModel>(mainVm.CurrentViewModel);
            await mainVm.NavigateToRouteAsync(RoutePaths.MaterialQuote, bypassGuard: true);
            Assert.IsType<MaterialQuoteViewModel>(mainVm.CurrentViewModel);
            await mainVm.NavigateToRouteAsync(RoutePaths.Plan, bypassGuard: true);
            Assert.IsType<PlanListViewModel>(mainVm.CurrentViewModel);
            await mainVm.NavigateToRouteAsync(RoutePaths.ImageLibrary, bypassGuard: true);
            Assert.IsType<ImageLibraryViewModel>(mainVm.CurrentViewModel);
            await mainVm.NavigateToRouteAsync(RoutePaths.AclUser, bypassGuard: true);
            Assert.IsType<AclUserViewModel>(mainVm.CurrentViewModel);
            await mainVm.NavigateToRouteAsync(RoutePaths.AclRole, bypassGuard: true);
            Assert.IsType<AclRoleViewModel>(mainVm.CurrentViewModel);
            await mainVm.NavigateToRouteAsync(RoutePaths.AclMenu, bypassGuard: true);
            Assert.IsType<AclMenuViewModel>(mainVm.CurrentViewModel);
            await mainVm.NavigateToRouteAsync(RoutePaths.AclApi, bypassGuard: true);
            Assert.IsType<AclApiViewModel>(mainVm.CurrentViewModel);
            await mainVm.NavigateToRouteAsync(RoutePaths.AclDepartment, bypassGuard: true);
            Assert.IsType<AclDepartmentViewModel>(mainVm.CurrentViewModel);
            await mainVm.NavigateToRouteAsync(RoutePaths.AclOperatingEntity, bypassGuard: true);
            Assert.IsType<AclOperatingEntityViewModel>(mainVm.CurrentViewModel);
            await mainVm.NavigateToRouteAsync(RoutePaths.AclAppVersion, bypassGuard: true);
            Assert.IsType<AclAppVersionViewModel>(mainVm.CurrentViewModel);

            // 2. 验证 Phase 5 全部 9 个业务弹窗无头挂载
            var matEdit = new MaterialEditWindow(new MaterialEditViewModel(apiClient));
            matEdit.Show(); Assert.True(matEdit.IsVisible); matEdit.Close();

            var matPrices = new MaterialPricesWindow(new MaterialPricesViewModel(apiClient, dialogs, new MaterialItem { Id = "m1", Model = "M8", Name = "螺钉" }, true));
            matPrices.Show(); Assert.True(matPrices.IsVisible); matPrices.Close();

            var quoteEdit = new MaterialQuoteEditWindow(new MaterialQuoteEditViewModel(apiClient, new NewCustomerMaterialItem { Id = "d1", MaterialModel = "M8" }));
            quoteEdit.Show(); Assert.True(quoteEdit.IsVisible); quoteEdit.Close();

            var planEdit = new PlanEditWindow(new PlanEditViewModel(apiClient, dialogs));
            planEdit.Show(); Assert.True(planEdit.IsVisible); planEdit.Close();

            var checkList = new AclCheckListWindow(new AclCheckListViewModel("授权测试", "副标题", [new AclCheckOptionVm("1", "出库管理", "/outbound", 0, true)], _ => Task.CompletedTask));
            checkList.Show(); Assert.True(checkList.IsVisible); checkList.Close();

            var userEdit = new AclUserEditWindow(new AclUserEditViewModel(apiClient));
            userEdit.Show(); Assert.True(userEdit.IsVisible); userEdit.Close();

            var nodeEdit = new AclNodeEditWindow(new AclNodeEditViewModel(apiClient, AclTreeKind.Menu, string.Empty));
            nodeEdit.Show(); Assert.True(nodeEdit.IsVisible); nodeEdit.Close();

            var entEdit = new AclOperatingEntityEditWindow(new AclOperatingEntityEditViewModel(apiClient));
            entEdit.Show(); Assert.True(entEdit.IsVisible); entEdit.Close();

            var verEdit = new AclAppVersionEditWindow(new AclAppVersionEditViewModel(apiClient, dialogs));
            verEdit.Show(); Assert.True(verEdit.IsVisible); verEdit.Close();

            mainWin.CloseWithoutPrompt();
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
