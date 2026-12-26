using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using ClosedXML.Excel;
using Xunit;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Modules.Home;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Infrastructure.Export;
using ZhengshiWMS.Infrastructure.Files;

namespace ZhengshiWMS.Tests;

public sealed class Phase1FoundationTests
{
    [Fact]
    public void MenuNormalizerFiltersRetiredSortsAndPlacesFinanceAfterPartner()
    {
        var raw = new List<MenuNode>
        {
            new() { Id = "m1", SortId = 90, Path = "/warehouse", Name = "Warehouse", Meta = new MenuMeta { Title = "仓储管理" } },
            new() { Id = "m2", SortId = 80, Path = "/account-center", Name = "AccountCenter", Meta = new MenuMeta { Title = "账户中心" } },
            new() { Id = "m3", SortId = 70, Path = "/finance", Name = "Finance", Meta = new MenuMeta { Title = "", Perms = "finance" }, Children = [
                new() { Id = "m3a", SortId = 2, Path = "/finance/invoice", Component = "/finance/invoice/index", Meta = new MenuMeta { Title = "" } },
                new() { Id = "m3b", SortId = 1, Path = "/finance/acceptance", Component = "/finance/acceptance/index", Meta = new MenuMeta { Title = "" } }
            ]},
            new() { Id = "m4", SortId = 30, Path = "/business_partner", Name = "Partner", Meta = new MenuMeta { Title = "", Perms = "business_partner" }, Children = [
                new() { Id = "m4a", SortId = 1, Path = "/business_partner/customer", Component = "/business_partner/customer/index", Meta = new MenuMeta { Title = "" } }
            ]},
            new() { Id = "m5", SortId = 10, Path = "/outbound", Name = "Outbound", Meta = new MenuMeta { Title = "出库管理" }, Children = [
                new() { Id = "m5a", SortId = 1, Path = "/outbound/fast", Component = "/outbound/fast/index", Meta = new MenuMeta { Title = "旧极速出库" } },
                new() { Id = "m5b", SortId = 2, Path = "/outbound/receipt2", Component = "/outbound/receipt/index2", Meta = new MenuMeta { Title = "出库单2" } },
                new() { Id = "m5c", SortId = 3, Path = "/outbound/receipt", Component = "/outbound/receipt/index", Meta = new MenuMeta { Title = "" } },
                new() { Id = "m5d", SortId = 4, Path = "/outbound/report", Component = "/outbound/report/index", Meta = new MenuMeta { Title = "" } }
            ]},
            new() { Id = "m6", SortId = 50, Path = "/plan", Component = "/plan/index", Meta = new MenuMeta { Title = "" } },
            new() { Id = "m7", SortId = 60, Path = "/material", Name = "Material", Meta = new MenuMeta { Title = "" }, Children = [
                new() { Id = "m7a", SortId = 1, Path = "/material/category", Component = "/material/category/index", Meta = new MenuMeta { Title = "物料分类", Perms = "material:category" } },
                new() { Id = "m7b", SortId = 2, Path = "/material/list", Component = "/material/list/index", Meta = new MenuMeta { Title = "" } },
                new() { Id = "m7c", SortId = 3, Path = "/material/quote", Component = "/material/quote/index", Meta = new MenuMeta { Title = "" } }
            ]}
        };

        var prepared = MenuNormalizer.PrepareNavigationMenus(raw);

        Assert.Equal(5, prepared.Count);
        Assert.Equal(["/outbound", "/business_partner", "/finance", "/plan", "/material"], prepared.Select(x => x.Path).ToArray());

        Assert.Equal("合作伙伴", prepared[1].Meta.Title);
        Assert.Equal("客户管理", prepared[1].Children[0].Meta.Title);
        Assert.Equal("客户财务", prepared[2].Meta.Title);
        Assert.Equal(["客户承兑", "销售开票记录"], prepared[2].Children.Select(x => x.Meta.Title).ToArray());

        // 出库旧菜单与出库单2均已被过滤，仅剩规范出库单管理 + 出库报表
        Assert.Equal(["/outbound/receipt", "/outbound/report"], prepared[0].Children.Select(x => x.Path).ToArray());
        Assert.Equal("出库单管理", prepared[0].Children[0].Meta.Title);
        Assert.Equal("/outbound/receipt/index", MenuNormalizer.NormalizeMenuComponentPath("/outbound/receipt/index2"));

        // 物料分类菜单已被过滤，仅保留物料清单与客户新增物料报价
        Assert.Equal(["/material/list", "/material/quote"], prepared[4].Children.Select(x => x.Path).ToArray());
    }

    [Fact]
    public void PermissionCheckerMatchesWebRbacMatrixWithoutOverPermissiveFallbacks()
    {
        var readOnlyList = new[] { new ButtonPermission { Perms = PermissionCodes.OutboundList } };
        Assert.False(PermissionChecker.CanDispatchOutbound(readOnlyList));
        Assert.False(PermissionChecker.CanFastOutbound(readOnlyList));

        var priceViewOnly = new[] { new ButtonPermission { Perms = PermissionCodes.OutboundPriceView } };
        Assert.True(PermissionChecker.CanViewOutboundPrice(priceViewOnly));
        Assert.False(PermissionChecker.CanFastOutbound(priceViewOnly));

        var dispatcher = new[] { new ButtonPermission { Perms = PermissionCodes.OutboundDispatch } };
        Assert.True(PermissionChecker.CanDispatchOutbound(dispatcher));
        Assert.True(PermissionChecker.CanReceiptOutbound(dispatcher));
        Assert.True(PermissionChecker.CanEditUnsignedOutbound(dispatcher));

        var financeApprover = new[] { new ButtonPermission { Perms = PermissionCodes.OutboundFinanceApprove } };
        Assert.True(PermissionChecker.CanViewOutboundPrice(financeApprover));
        Assert.True(PermissionChecker.CanFastOutbound(financeApprover));
        Assert.True(PermissionChecker.CanFinanceApproveOutbound(financeApprover));

        var inboundPriceViewer = new[] { new ButtonPermission { Perms = PermissionCodes.InboundPriceView } };
        Assert.True(PermissionChecker.CanViewInboundPrice(inboundPriceViewer));
        Assert.False(PermissionChecker.CanFastInbound(inboundPriceViewer));
    }

    [Fact]
    public void MoneyPrecisionHandlesCentsTaxAndChineseUpperAccurately()
    {
        Assert.Equal(12345L, MoneyPrecision.ToCents(123.45m));
        Assert.Equal(123.45m, MoneyPrecision.FromCents(12345L));
        Assert.Equal(13.00m, MoneyPrecision.ComputeTaxAmount(100m, 13m));

        Assert.Equal("零元整", MoneyPrecision.ToChineseUpper(0m));
        Assert.Equal("壹仟贰佰叁拾肆元伍角整", MoneyPrecision.ToChineseUpper(1234.50m));
        Assert.Equal("壹拾万元整", MoneyPrecision.ToChineseUpper(100000m));
        Assert.Equal("壹拾万零伍拾元零捌分", MoneyPrecision.ToChineseUpper(100050.08m));
        Assert.Equal("负捌角伍分", MoneyPrecision.ToChineseUpper(-0.85m));
    }

    [Fact]
    public void TreeTableAdapterSupportsExpandCollapseAndDepthProjection()
    {
        var roots = new[]
        {
            new MenuNode
            {
                Id = "root-1",
                Name = "紧固件",
                Children =
                [
                    new MenuNode
                    {
                        Id = "child-1",
                        Name = "螺栓",
                        Children = [new MenuNode { Id = "leaf-1", Name = "外六角螺栓" }]
                    }
                ]
            }
        };

        var adapter = new TreeTableAdapter<MenuNode>();
        adapter.Load(roots, x => x.Id, x => x.Children, expandAllByDefault: true);
        Assert.Equal(3, adapter.GetVisibleRows().Count);
        Assert.Equal([0, 1, 2], adapter.GetVisibleRows().Select(x => x.Depth).ToArray());

        Assert.True(adapter.ToggleExpand("child-1"));
        Assert.Equal(2, adapter.GetVisibleRows().Count);

        adapter.SetExpandAll(false);
        Assert.Single(adapter.GetVisibleRows());

        adapter.SetExpandAll(true);
        Assert.Equal(3, adapter.GetVisibleRows().Count);
    }

    [Fact]
    public async Task IdempotentWriteCoordinatorLocksSameKeyOnUncertainFailureAndResetsOnBusinessError()
    {
        var coordinator = new IdempotentWriteCoordinator("fin");

        var uncertain = await coordinator.ExecuteAsync<string>((_, _) =>
            throw new ApiTransportException("timeout", isTimeout: true));
        Assert.Equal(IdempotentSubmitOutcome.UncertainLocked, uncertain.Outcome);
        Assert.True(coordinator.IsLockedUncertain);
        var lockedKey = uncertain.IdempotencyKey;
        Assert.False(string.IsNullOrWhiteSpace(lockedKey));

        // 显式重试必须复用同一个幂等键，成功后解锁并清空
        string? seenRetryKey = null;
        var retried = await coordinator.ExecuteAsync((key, _) =>
        {
            seenRetryKey = key;
            return Task.FromResult("ok");
        });
        Assert.Equal(IdempotentSubmitOutcome.Succeeded, retried.Outcome);
        Assert.Equal(lockedKey, seenRetryKey);
        Assert.False(coordinator.IsLockedUncertain);
        Assert.Null(coordinator.ActiveIdempotencyKey);

        // 业务校验失败（400）自动释放旧键
        var rejected = await coordinator.ExecuteAsync<string>((_, _) =>
            throw new ApiBusinessException(400, "金额不能为负"));
        Assert.Equal(IdempotentSubmitOutcome.BusinessRejected, rejected.Outcome);
        Assert.False(coordinator.IsLockedUncertain);
        Assert.Null(coordinator.ActiveIdempotencyKey);
    }

    [Fact]
    public void ClosedXmlReportExporterWritesReadableWorkbookAndUtf8BomCsv()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "zhengshi-wms-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var exporter = new ClosedXmlReportExporter();
            var xlsxPath = Path.Combine(tempDir, "outbound-report.xlsx");
            exporter.ExportWorkbook(xlsxPath,
            [
                new ExcelTableSheet(
                    SheetName: "出库对账汇总",
                    TitleBanner: "诸城市双喜机械有限公司 · 出库对账单",
                    SubtitleBanner: "统计区间：2026-12-01 至 2026-12-25",
                    Headers: ["单号", "物料名称", "数量", "金额"],
                    Rows:
                    [
                        ["O-202612-001", "内六角螺栓", 100m, 250.50m],
                        ["O-202612-001", "弹簧垫片", 200m, 40.00m]
                    ],
                    ColumnNumberFormats: [null, null, "0.###", "#,##0.00"],
                    Merges: [new ExcelCellMerge(0, 0, 1, 0)],
                    FooterLines: [$"合计金额：{MoneyPrecision.FormatYuan(290.50m)}（{MoneyPrecision.ToChineseUpper(290.50m)}）"])
            ]);

            Assert.True(File.Exists(xlsxPath));
            using (var wb = new XLWorkbook(xlsxPath))
            {
                var ws = wb.Worksheet("出库对账汇总");
                Assert.Equal("单号", ws.Cell(3, 1).GetString());
                Assert.Equal("内六角螺栓", ws.Cell(4, 2).GetString());
                Assert.Equal(250.50m, ws.Cell(4, 4).GetValue<decimal>());
                Assert.Single(ws.MergedRanges, r => r.RangeAddress.FirstAddress.RowNumber == 4 && r.RangeAddress.LastAddress.RowNumber == 5);
            }

            var csvPath = Path.Combine(tempDir, "quotes.csv");
            exporter.ExportCsvUtf8Bom(csvPath, ["物料", "备注"], [["螺栓,M8", "含\"引号\""]]);
            var rawBytes = File.ReadAllBytes(csvPath);
            Assert.True(rawBytes.Length > 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF);
            var text = File.ReadAllText(csvPath, Encoding.UTF8);
            Assert.Contains("\"螺栓,M8\",\"含\"\"引号\"\"\"", text);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task AppUpdateServiceVerifiesSha256AndRejectsCorruptedDownload()
    {
        var payloadBytes = Encoding.UTF8.GetBytes("fake-installer-binary-payload-v3.2.0");
        var validHash = Convert.ToHexString(SHA256.HashData(payloadBytes)).ToLowerInvariant();
        Uri? seenCheckUri = null;

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.AppVersionCheck)
            {
                seenCheckUri = req.RequestUri;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        has_update = true,
                        update_mode = "optional",
                        latest_version_name = "3.2.0",
                        latest_version_code = 30200,
                        title = "发现新版本 3.2.0",
                        release_notes = "新增出库报表",
                        download_url = "/app/version/download/ZhengshiWMS-Setup-amd64-3.2.0.exe",
                        file_size = payloadBytes.Length,
                        sha256 = validHash
                    }
                }));
            }
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payloadBytes)
            });
        });

        var tempDir = Path.Combine(Path.GetTempPath(), "zhengshi-wms-update-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var http = new HttpClient(handler);
            var client = new WmsApiClient(http, baseUrl: "https://wmsx.example.test");
            var svc = new AppUpdateService(client, tempDir);

            var check = await svc.CheckForUpdatesAsync();
            Assert.True(check.HasUpdate);
            Assert.Equal("3.2.0", check.LatestVersionName);
            Assert.NotNull(seenCheckUri);
            Assert.Contains("platform=windows", seenCheckUri!.Query);
            Assert.Contains($"version_code={ClientConstants.VersionCode}", seenCheckUri.Query);

            var downloaded = await svc.DownloadInstallerAsync(check);
            Assert.True(File.Exists(downloaded));

            // 篡改哈希必须拦截并清理临时文件
            check.Sha256 = new string('0', 64);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.DownloadInstallerAsync(check));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModelDefaultsToHomeBuildsDynamicSidebarAndSupportsComingSoonAndPasswordChange()
    {
        var logoutCalled = false;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.AuthLogout)
            {
                logoutCalled = true;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
            }
            if (req.RequestUri!.AbsolutePath == ApiRoutes.AppVersionCheck)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { has_update = true, update_mode = "optional", latest_version_name = "3.2.0", latest_version_code = 30200, title = "新版本" }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var cfgStore = new InMemoryConfigStore();
        var sessStore = new InMemorySessionStore();
        var sessionManager = new SessionManager(apiClient, cfgStore, sessStore);
        var workflow = new OutboundWorkflowService(apiClient);
        var dialogs = new FakeDialogService { ChangePasswordResult = true };
        var updateSvc = new AppUpdateService(apiClient);

        var session = new UserSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Login = new LoginData { Name = "李会计", Mobile = "13900001111", Token = "tok" },
            Profile = new UserProfile { Name = "李会计", DepartmentName = "财务部", CompanyName = "双喜机械" },
            Permissions = new AccountPermissions
            {
                Menus =
                [
                    new MenuNode { Id = "1", SortId = 1, Path = "/outbound", Meta = new MenuMeta { Title = "出库管理" }, Children = [
                        new MenuNode { Id = "1a", SortId = 1, Path = "/outbound/receipt", Component = "/outbound/receipt/index", Meta = new MenuMeta { Title = "出库单管理" } },
                        new MenuNode { Id = "1b", SortId = 2, Path = "/outbound/report", Component = "/outbound/report/index", Meta = new MenuMeta { Title = "出库报表" } }
                    ]},
                    new MenuNode { Id = "2", SortId = 2, Path = "/finance", Meta = new MenuMeta { Title = "客户财务" }, Children = [
                        new MenuNode { Id = "2a", SortId = 1, Path = "/finance/acceptance", Component = "/finance/acceptance/index", Meta = new MenuMeta { Title = "客户承兑" } }
                    ]}
                ],
                Buttons =
                [
                    new ButtonPermission { Perms = PermissionCodes.OutboundDispatch },
                    new ButtonPermission { Perms = PermissionCodes.OutboundFinanceApprove }
                ]
            }
        };

        using var mainVm = new MainViewModel(session, sessionManager, apiClient, workflow, dialogs, updateSvc);

        // 1. 登录后默认进入首页工作台
        Assert.Equal(RoutePaths.Home, mainVm.CurrentRoutePath);
        Assert.IsType<HomeViewModel>(mainVm.CurrentViewModel);

        // 2. 动态侧边栏：首页(自动补位) + 出库管理(2子项分组) + 客户承兑(单子项自动提升)
        Assert.Equal(3, mainVm.SidebarItems.Count);
        Assert.Equal(RoutePaths.Home, mainVm.SidebarItems[0].RoutePath);
        Assert.True(mainVm.SidebarItems[1].IsGroup);
        Assert.Equal(2, mainVm.SidebarItems[1].Children.Count);
        Assert.False(mainVm.SidebarItems[2].IsGroup);
        Assert.Equal(RoutePaths.FinanceAcceptance, mainVm.SidebarItems[2].RoutePath);

        // 3. 首页常用账簿卡片按权限生成
        Assert.True(mainVm.HomeVm.QuickEntries.Count >= 3);

        // 4. 所有 20 个既定模块均已实现，跳转未知未来路由时仍安全进入承接页兜底
        Assert.All(HomeWorkspaceHelper.AllModules, m => Assert.True(m.IsImplemented, $"{m.RoutePath} 应标记为已就绪"));
        await mainVm.NavigateToRouteAsync("/future/unregistered");
        Assert.IsType<ModuleComingSoonViewModel>(mainVm.CurrentViewModel);
        Assert.Equal("/future/unregistered", mainVm.CurrentRoutePath);

        // 5. 静默检查更新会更新首页与顶栏徽标，不强弹窗
        await mainVm.CheckForUpdatesAsync(silent: true);
        Assert.True(mainVm.HasAvailableUpdate);
        Assert.Contains("3.2.0", mainVm.UpdateBadgeText);
        Assert.True(mainVm.HomeVm.HasUpdateBanner);
        Assert.Null(dialogs.ShownUpdateVersion);

        // 6. 密码修改成功后强制注销并触发 LoggedOut
        var loggedOut = false;
        mainVm.LoggedOut += () => loggedOut = true;
        await mainVm.OpenChangePasswordCommand.ExecuteAsync(null);
        Assert.True(logoutCalled);
        Assert.True(loggedOut);
    }

    [Fact]
    public void MainWindowSizingEnforcesMinimumAndStartupDefaultsAcrossResolutions()
    {
        // 1. 标准 1080p 桌面屏幕（WorkArea 1920×1040）：默认居中 1480×920，最小 1280×760
        var desktopWork = new ScreenRect(0, 0, 1920, 1040);
        var desktopDefaults = MainWindowSizing.ResolveInitialBounds(null, desktopWork, desktopWork);
        Assert.Equal(1280, desktopDefaults.MinWidth);
        Assert.Equal(760, desktopDefaults.MinHeight);
        Assert.Equal(1480, desktopDefaults.Width);
        Assert.Equal(920, desktopDefaults.Height);
        Assert.Equal(220, desktopDefaults.Left);
        Assert.Equal(60, desktopDefaults.Top);
        Assert.False(desktopDefaults.Maximized);

        // 2. 1080p@125% 常见笔记本屏（WorkArea 1536×824）：最小仍保持 1280×760，默认高度贴合 824 不压任务栏
        var laptopWork = new ScreenRect(0, 0, 1536, 824);
        var laptopDefaults = MainWindowSizing.ResolveInitialBounds(null, laptopWork, laptopWork);
        Assert.Equal(1280, laptopDefaults.MinWidth);
        Assert.Equal(760, laptopDefaults.MinHeight);
        Assert.Equal(1480, laptopDefaults.Width);
        Assert.Equal(824, laptopDefaults.Height);
        Assert.Equal(28, laptopDefaults.Left);
        Assert.Equal(0, laptopDefaults.Top);

        // 3. 较矮小屏（1366×728 工作区）：最小高度安全退让至 728 避免溢出，最小宽度保持 1280
        var compactWork = new ScreenRect(0, 0, 1366, 728);
        var compactDefaults = MainWindowSizing.ResolveInitialBounds(null, compactWork, compactWork);
        Assert.Equal(1280, compactDefaults.MinWidth);
        Assert.Equal(728, compactDefaults.MinHeight);
        Assert.Equal(1366, compactDefaults.Width);
        Assert.Equal(728, compactDefaults.Height);

        // 4. 旧版本保存的过小尺寸（如 1100×700）自动升级为默认舒适尺寸，同时保留最大化偏好
        var legacySmall = new WindowLayoutConfig
        {
            BoundsSet = true,
            Width = 1100,
            Height = 700,
            Left = 40,
            Top = 40,
            Maximized = true
        };
        var upgraded = MainWindowSizing.ResolveInitialBounds(legacySmall, desktopWork, desktopWork);
        Assert.Equal(1480, upgraded.Width);
        Assert.Equal(920, upgraded.Height);
        Assert.True(upgraded.Maximized);

        // 5. 合法自定义大尺寸按用户保存偏好还原并约束在虚拟屏幕范围内
        var customSaved = new WindowLayoutConfig
        {
            BoundsSet = true,
            Width = 1600,
            Height = 960,
            Left = 100,
            Top = 30,
            Maximized = false
        };
        var restored = MainWindowSizing.ResolveInitialBounds(customSaved, desktopWork, desktopWork);
        Assert.Equal(1600, restored.Width);
        Assert.Equal(960, restored.Height);
        Assert.Equal(100, restored.Left);
        Assert.Equal(30, restored.Top);
        Assert.False(restored.Maximized);
    }
}
