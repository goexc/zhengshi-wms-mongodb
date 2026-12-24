using System.Net.Http;
using System.Windows;
using Xunit;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.App.Views;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Infrastructure.Tray;

namespace ZhengshiWMS.Tests;

[Collection(WpfStaCollection.Name)]
public sealed class TrayIconTests(WpfStaFixture wpf)
{
    [Fact]
    public void BuildAndFormatTooltipRespectsWindows63CharLimit()
    {
        var loggedOut = TrayIconService.BuildTooltipText(new TrayMenuState(false, "", "", false, false));
        Assert.Equal("正时 WMS（未登录）", loggedOut);

        var loggedIn = TrayIconService.BuildTooltipText(new TrayMenuState(true, "王师傅", "生产环境", true, false));
        Assert.Equal("正时 WMS - 王师傅 · 生产环境", loggedIn);

        var veryLong = new string('名', 100);
        var formatted = TrayIconService.FormatTooltip(veryLong);
        Assert.Equal(63, formatted.Length);
        Assert.EndsWith("…", formatted);
    }

    [Fact]
    public void TrayIconServiceInitializesUpdatesAndDisposesCleanlyOnStaThread()
    {
        wpf.Run(() =>
        {
            using var tray = new TrayIconService();
            tray.Initialize();
            tray.UpdateState(new TrayMenuState(true, "测试仓管", "生产环境", CanDispatch: true, CanFastReceipt: true));
            tray.UpdateState(new TrayMenuState(false, string.Empty, string.Empty, false, false));
        });
    }

    [Fact]
    public void ClosingMainWindowHidesToTrayWithoutClosingAndRestoresCleanly()
    {
        wpf.Run(() =>
        {
            var handler = new StubHttpMessageHandler((_, _) =>
                Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } })));
            using var http = new HttpClient(handler);
            var apiClient = new WmsApiClient(http);
            var sessionManager = new SessionManager(apiClient, new InMemoryConfigStore(), new InMemorySessionStore());
            var session = new UserSession
            {
                ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
                Login = new LoginData { Name = "托盘测试", Mobile = "13800001111", Token = "tok" },
                Profile = new UserProfile { Name = "托盘测试", CompanyName = "双喜" },
                Permissions = new AccountPermissions()
            };

            using var mainVm = new MainViewModel(session, sessionManager, apiClient, new OutboundWorkflowService(apiClient), new FakeDialogService());
            var win = new MainWindow(mainVm, sessionManager)
            {
                Left = -3000,
                Top = -3000,
                WindowStartupLocation = WindowStartupLocation.Manual
            };

            var hiddenCount = 0;
            var closedCount = 0;
            win.HiddenToTray += () => hiddenCount++;
            win.Closed += (_, _) => closedCount++;

            win.Show();
            WpfStaFixture.PumpDispatcher();
            Assert.True(win.IsVisible);

            // 第一次点击右上角 × 关闭按钮：应取消关闭并隐藏到托盘，绝不触发 Closed
            win.Close();
            WpfStaFixture.PumpDispatcher();
            Assert.Equal(1, hiddenCount);
            Assert.Equal(0, closedCount);
            Assert.False(win.IsVisible);
            Assert.False(win.ShowInTaskbar);

            // 模拟点击托盘图标恢复窗口
            win.RestoreFromTray();
            WpfStaFixture.PumpDispatcher();
            Assert.True(win.IsVisible);
            Assert.True(win.ShowInTaskbar);
            Assert.Equal(0, closedCount);

            // 第二次点击右上角 × 关闭按钮：仍应稳定隐藏到托盘
            win.Close();
            WpfStaFixture.PumpDispatcher();
            Assert.Equal(2, hiddenCount);
            Assert.Equal(0, closedCount);
            Assert.False(win.IsVisible);

            // 模拟右键托盘「彻底退出程序」：真正关闭并触发 Closed
            Assert.True(win.RequestRealExit(skipConfirm: true));
            WpfStaFixture.PumpDispatcher();
            Assert.Equal(1, closedCount);
        });
    }
}
