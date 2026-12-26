using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Modules.Acl;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Modules.Finance;
using ZhengshiWMS.App.Modules.Home;
using ZhengshiWMS.App.Modules.Inbound;
using ZhengshiWMS.App.Modules.Materials;
using ZhengshiWMS.App.Modules.Media;
using ZhengshiWMS.App.Modules.Outbound;
using ZhengshiWMS.App.Modules.Partners;
using ZhengshiWMS.App.Modules.Plan;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.App.Views;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Infrastructure.Export;
using ZhengshiWMS.Infrastructure.Files;

namespace ZhengshiWMS.Tests;

[Collection(WpfStaCollection.Name)]
public sealed class UiSmokeTests(WpfStaFixture wpf)
{
    [Fact]
    public void AllWpfViewsAndWindowsInstantiateCleanlyOnStaThread()
    {
        wpf.Run(() =>
        {
            var handler = new StubHttpMessageHandler((req, _) =>
            {
                var p = req.RequestUri!.AbsolutePath;
                if (p == ApiRoutes.OutboundPage || p == ApiRoutes.OutboundPage2 || p == ApiRoutes.CustomerList)
                {
                    return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
                }
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
            });
            using var http = new HttpClient(handler);
            var apiClient = new WmsApiClient(http);
            var cfgStore = new InMemoryConfigStore();
            var sessStore = new InMemorySessionStore();
            var sessionManager = new SessionManager(apiClient, cfgStore, sessStore);
            var workflow = new OutboundWorkflowService(apiClient);
            var dialogs = new FakeDialogService();

            var session = new UserSession
            {
                ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
                Login = new LoginData { Name = "测试仓管", Mobile = "13800001111", Token = "t" },
                Profile = new UserProfile { Name = "测试仓管", DepartmentName = "仓储部", CompanyName = "双喜机械" },
                Permissions = new AccountPermissions
                {
                    Buttons =
                    [
                        new ButtonPermission { Name = "极速开单", Perms = "outbound:order:dispatch" },
                        new ButtonPermission { Name = "确认签收", Perms = "outbound:order:receipt" },
                        new ButtonPermission { Name = "极速签收", Perms = "outbound:order:fast" }
                    ]
                }
            };

            var sampleOrder = new OutboundOrderItem
            {
                Id = "65f000000000000000000001",
                Code = "D-20261224-001",
                Status = OutboundStatuses.Dispatched,
                Type = OutboundTypes.Sale,
                CustomerId = "65f000000000000000000002",
                CustomerName = "测试客户"
            };

            var loginWin = new LoginWindow(new LoginViewModel(sessionManager));
            Assert.NotNull(loginWin);

            using var mainVm = new MainViewModel(session, sessionManager, apiClient, workflow, dialogs);
            Assert.Equal(RoutePaths.Home, mainVm.CurrentRoutePath);
            var mainWin = new MainWindow(mainVm, sessionManager);
            Assert.NotNull(mainWin);
            Assert.True(mainWin.MinWidth >= MainWindowSizing.AbsoluteFloorWidth);
            Assert.True(mainWin.MinHeight >= MainWindowSizing.AbsoluteFloorHeight);
            Assert.True(mainWin.Width >= mainWin.MinWidth);
            Assert.True(mainWin.Height >= mainWin.MinHeight);

            var homeView = new HomeView { DataContext = mainVm.HomeVm };
            Assert.NotNull(homeView);

            var comingSoonView = new ModuleComingSoonView { DataContext = new ModuleComingSoonViewModel(RoutePaths.InboundReceipt, _ => Task.CompletedTask) };
            Assert.NotNull(comingSoonView);

            var listView = new OutboundListView { DataContext = mainVm.OutboundListVm };
            Assert.NotNull(listView);
            listView.Measure(new Size(1280, 720));
            listView.Arrange(new Rect(0, 0, 1280, 720));
            listView.UpdateLayout();
            var queueButtons = FindLogicalChildren<RadioButton>(listView)
                .Where(b => b.GroupName == "OutboundQueue")
                .ToList();
            Assert.Equal(4, queueButtons.Count);
            Assert.Equal("全部单据", queueButtons[0].Content?.ToString());
            Assert.Equal("0", queueButtons[0].CommandParameter?.ToString());
            Assert.True(queueButtons[0].IsChecked);
            Assert.Equal("1", queueButtons[1].CommandParameter?.ToString());
            Assert.Equal("2", queueButtons[2].CommandParameter?.ToString());
            Assert.Equal("3", queueButtons[3].CommandParameter?.ToString());
            Assert.Equal("已签收", queueButtons[3].Content?.ToString());
            // 一体化纸单视图，不再包含主从拆分控件
            Assert.Empty(FindLogicalChildren<GridSplitter>(listView));
            Assert.Empty(FindLogicalChildren<DataGrid>(listView));

            var dispatchView = new FastDispatchView { DataContext = mainVm.FastDispatchVm };
            Assert.NotNull(dispatchView);

            var receiptView = new FastReceiptView { DataContext = mainVm.FastReceiptVm };
            Assert.NotNull(receiptView);

            var changePwdWin = new ChangePasswordWindow(apiClient);
            Assert.NotNull(changePwdWin);

            var quickSearchWin = new QuickSearchWindow(mainVm.BuildQuickSearchEntries());
            Assert.NotNull(quickSearchWin);

            var updateWin = new AppUpdateWindow(new AppUpdateService(apiClient), new AppVersionCheckData
            {
                HasUpdate = true,
                LatestVersionName = "3.2.0",
                Title = "测试新版本",
                ReleaseNotes = "1. 新增出库报表"
            });
            Assert.NotNull(updateWin);

            var paginationBar = new PaginationBar { TotalCount = 128, Page = 2, PageSize = 20 };
            Assert.Equal(7, paginationBar.TotalPages);

            var filterPanel = new FilterPanel();
            Assert.NotNull(filterPanel);

            var zoomViewer = new ImageZoomViewer();
            zoomViewer.SetZoom(1.5);
            zoomViewer.RotateBy(90);
            Assert.Equal(1.5, zoomViewer.CurrentZoom);
            Assert.Equal(90, zoomViewer.CurrentRotationAngle);
            zoomViewer.ResetTransform();
            Assert.Equal(1.0, zoomViewer.CurrentZoom);
            Assert.Equal(0, zoomViewer.CurrentRotationAngle);

            var attachMgr = new AttachmentManagerControl();
            Assert.NotNull(attachMgr);

            var confirmWin = new ConfirmReceiptWindow(new ConfirmReceiptViewModel(apiClient, dialogs, sampleOrder));
            Assert.NotNull(confirmWin);

            var doc = new DeliveryPrintDocument(sampleOrder, [], "双喜机械");
            var printWin = new DeliveryPrintPreviewWindow(new DeliveryPrintPreviewViewModel(sessionManager, dialogs, doc));
            Assert.NotNull(printWin);

            var qrWin = new OrderQrCodeWindow(sampleOrder);
            Assert.NotNull(qrWin);

            var pickerWin = new MaterialPickerWindow(new MaterialPickerViewModel(apiClient));
            Assert.NotNull(pickerWin);

            var priceWin = new MaterialPriceHistoryWindow(apiClient, new MaterialItem { Id = "65f100000000000000000001", Name = "螺栓", Model = "M8" }, null);
            Assert.NotNull(priceWin);

            var attachWin = new AttachmentViewerWindow(apiClient, "回单", []);
            Assert.NotNull(attachWin);

            // Phase 2 新增窗口与出库报表视图
            var promptWin = new PromptTextWindow("退回重签", "请输入退回原因");
            Assert.NotNull(promptWin);

            var lockWin = new DocumentLockWindow("出库单", [sampleOrder.Id], [sampleOrder.Code], isUnlock: false, (_, _) => Task.CompletedTask);
            Assert.NotNull(lockWin);

            var approveWin = new OutboundFinanceApproveWindow(apiClient, new OutboundFinanceApproveViewModel(apiClient, dialogs, sampleOrder));
            Assert.NotNull(approveWin);

            var reviseWin = new OutboundReviseWindow(new OutboundReviseViewModel(apiClient, dialogs, sampleOrder));
            Assert.NotNull(reviseWin);

            var correctWin = new OutboundCorrectWindow(new OutboundCorrectViewModel(apiClient, dialogs, sampleOrder));
            Assert.NotNull(correctWin);

            var removeWin = new OutboundRemoveWindow(new OutboundRemoveViewModel(apiClient, sampleOrder.Id, sampleOrder.Code));
            Assert.NotNull(removeWin);

            var reportDoc = OutboundReportBuilder.BuildPrintDocument(
                OutboundReportBuilder.Analyze([]),
                OutboundReportViewMode.ByMaterial,
                "双喜机械",
                "测试客户",
                "2026-12-01",
                "2026-12-25");
            var reportPrintWin = new ReportPrintPreviewWindow(new ReportPrintPreviewViewModel(sessionManager, dialogs, reportDoc));
            Assert.NotNull(reportPrintWin);

            var reportView = new OutboundReportView
            {
                DataContext = new OutboundReportViewModel(apiClient, session, dialogs, new ClosedXmlReportExporter(), (_, _) => { })
            };
            Assert.NotNull(reportView);

            // Phase 3 新增入库单管理、入库报表与全流程模态窗口
            var sampleInbound = new InboundReceiptItem
            {
                Id = "65f000000000000000000011",
                Code = "I-2612-001",
                Type = InboundTypes.Purchase,
                Status = "已入库",
                FinanceStatus = InboundFinanceStatuses.PendingReview,
                SupplierId = "sup-1",
                SupplierName = "华东钢材有限公司",
                Materials =
                [
                    new InboundMaterialItem { Index = 1, Id = "m1", Name = "圆钢", Model = "Φ20", Unit = "吨", Quantity = 5m, Price = 4200m }
                ]
            };

            var inboundListView = new InboundListView { DataContext = mainVm.InboundListVm };
            Assert.NotNull(inboundListView);
            inboundListView.Measure(new Size(1280, 720));
            inboundListView.Arrange(new Rect(0, 0, 1280, 720));
            inboundListView.UpdateLayout();
            var inboundQueueButtons = FindLogicalChildren<RadioButton>(inboundListView)
                .Where(b => b.GroupName == "InboundQueue")
                .ToList();
            Assert.Equal(3, inboundQueueButtons.Count);
            Assert.Equal("全部单据", inboundQueueButtons[0].Content?.ToString());
            Assert.True(inboundQueueButtons[0].IsChecked);
            // 一体化纸单视图，不再包含主从拆分控件
            Assert.Empty(FindLogicalChildren<GridSplitter>(inboundListView));
            Assert.Empty(FindLogicalChildren<DataGrid>(inboundListView));

            var inboundReportView = new InboundReportView
            {
                DataContext = new InboundReportViewModel(apiClient, session, dialogs, new ClosedXmlReportExporter(), (_, _) => { })
            };
            Assert.NotNull(inboundReportView);

            var inboundQuickWin = new InboundQuickWindow(new InboundQuickViewModel(apiClient, dialogs));
            Assert.NotNull(inboundQuickWin);

            var inboundFastWin = new InboundFastWindow(new InboundFastViewModel(apiClient, dialogs));
            Assert.NotNull(inboundFastWin);

            var inboundApproveWin = new InboundFinanceApproveWindow(apiClient, new InboundFinanceApproveViewModel(apiClient, dialogs, sampleInbound));
            Assert.NotNull(inboundApproveWin);

            var inboundReviseWin = new InboundReviseWindow(new InboundReviseViewModel(apiClient, sampleInbound));
            Assert.NotNull(inboundReviseWin);

            var inboundCorrectWin = new InboundCorrectWindow(new InboundCorrectViewModel(apiClient, dialogs, sampleInbound));
            Assert.NotNull(inboundCorrectWin);

            var inboundRemoveWin = new InboundRemoveWindow(new InboundRemoveViewModel(apiClient, sampleInbound.Id, sampleInbound.Code));
            Assert.NotNull(inboundRemoveWin);

            var inboundRecordWin = new InboundRecordWindow(new InboundRecordViewModel(apiClient, sampleInbound, canViewPrice: false));
            Assert.NotNull(inboundRecordWin);

            var inboundQrWin = new OrderQrCodeWindow("入库单号二维码", sampleInbound.Code, "供应商：华东钢材");
            Assert.NotNull(inboundQrWin);

            // Phase 4 新增往来管理与客户财务视图/窗口
            var customerListView = new CustomerListView
            {
                DataContext = new CustomerListViewModel(apiClient, session, dialogs, (_, _) => Task.CompletedTask, (_, _) => { })
            };
            Assert.NotNull(customerListView);

            var supplierListView = new SupplierListView
            {
                DataContext = new SupplierListViewModel(apiClient, session, dialogs, (_, _) => { })
            };
            Assert.NotNull(supplierListView);

            var carrierListView = new CarrierListView
            {
                DataContext = new CarrierListViewModel(apiClient, session, dialogs, (_, _) => { })
            };
            Assert.NotNull(carrierListView);

            var partnerEditorWin = new PartnerEditorWindow(new PartnerEditorViewModel(apiClient, dialogs, PartnerKind.Customer));
            Assert.NotNull(partnerEditorWin);

            var partnerStatusWin = new PartnerStatusWindow("变更客户状态", "测试客户", CustomerStatuses.Potential, CustomerStatuses.Selectable, (_, _) => Task.CompletedTask);
            Assert.NotNull(partnerStatusWin);

            var reconciledDateWin = new PartnerReconciledDateWindow("客户", "测试客户", 0, (_, _) => Task.CompletedTask);
            Assert.NotNull(reconciledDateWin);

            var partnerTxWin = new PartnerTransactionWindow(new PartnerTransactionViewModel(apiClient, dialogs, PartnerKind.Supplier, "sup-1", "华东钢材", 12000m, 0m));
            Assert.NotNull(partnerTxWin);

            var acceptanceLedgerView = new FinanceDocumentLedgerView
            {
                DataContext = new FinanceDocumentLedgerViewModel(apiClient, session, dialogs, FinanceDocumentKind.Acceptance, (_, _) => { })
            };
            Assert.NotNull(acceptanceLedgerView);

            var salesInvoiceLedgerView = new FinanceDocumentLedgerView
            {
                DataContext = new FinanceDocumentLedgerViewModel(apiClient, session, dialogs, FinanceDocumentKind.CustomerInvoice, (_, _) => { })
            };
            Assert.NotNull(salesInvoiceLedgerView);

            var supplierInvoiceLedgerView = new FinanceDocumentLedgerView
            {
                DataContext = new FinanceDocumentLedgerViewModel(apiClient, session, dialogs, FinanceDocumentKind.SupplierInvoice, (_, _) => { })
            };
            Assert.NotNull(supplierInvoiceLedgerView);

            var sampleAcceptance = new CustomerAcceptanceItem
            {
                Id = "acc-1",
                CustomerId = "cust-1",
                CustomerName = "双喜机械",
                BillNumber = "CD-202612-001",
                Amount = 50000m,
                Status = FinanceDocumentStatuses.Pending,
                Version = 1
            };
            var sampleCustomerInvoice = new CustomerInvoiceItem
            {
                Id = "inv-1",
                CustomerId = "cust-1",
                CustomerName = "双喜机械",
                InvoiceNumber = "FP-202612-001",
                TaxRate = 13m,
                AmountExcludingTax = 10000m,
                TaxAmount = 1300m,
                TotalAmount = 11300m,
                Status = FinanceDocumentStatuses.Active,
                Version = 1
            };
            var sampleSupplierInvoice = new SupplierInvoiceItem
            {
                Id = "sinv-1",
                SupplierId = "sup-1",
                SupplierName = "华东钢材",
                InvoiceNumber = "JX-202612-001",
                TaxRate = 13m,
                AmountExcludingTax = 20000m,
                TaxAmount = 2600m,
                TotalAmount = 22600m,
                Status = FinanceDocumentStatuses.Active,
                Version = 1
            };

            Assert.NotNull(new FinanceDocumentEditorWindow(new FinanceDocumentEditorViewModel(apiClient, dialogs, FinanceDocumentKind.Acceptance)));
            Assert.NotNull(new FinanceDocumentEditorWindow(new FinanceDocumentEditorViewModel(apiClient, dialogs, FinanceDocumentKind.CustomerInvoice)));
            Assert.NotNull(new FinanceDocumentEditorWindow(new FinanceDocumentEditorViewModel(apiClient, dialogs, FinanceDocumentKind.SupplierInvoice)));
            Assert.NotNull(new FinanceDocumentDetailWindow(dialogs, sampleAcceptance));
            Assert.NotNull(new FinanceDocumentDetailWindow(dialogs, sampleCustomerInvoice));
            Assert.NotNull(new FinanceDocumentDetailWindow(dialogs, sampleSupplierInvoice));
            Assert.NotNull(new AcceptanceRedeemWindow(new AcceptanceRedeemViewModel(apiClient, dialogs, sampleAcceptance)));
            Assert.NotNull(new InvoiceOpeningBalanceWindow(
                FinanceDocumentStatuses.SideSupplier,
                new InvoiceReconciliationPartner { PartnerId = "sup-1", PartnerName = "华东钢材" },
                (_, _) => Task.CompletedTask));
            Assert.NotNull(new InvoiceReconciliationView
            {
                DataContext = new InvoiceReconciliationViewModel(apiClient, session, dialogs, new ClosedXmlReportExporter(), (_, _) => { })
            });

            // Phase 5 新增物料管理、客户新料报价、计划管理与素材图库视图/窗口
            var sampleMaterial = new MaterialItem { Id = "mat-1", Name = "内六角螺栓", Model = "M10×30", Specification = "304", Unit = "个" };
            var sampleDelivery = new NewCustomerMaterialItem { Id = "del-1", CustomerId = "cust-1", CustomerName = "双喜机械", MaterialId = "mat-1", MaterialName = "内六角螺栓", MaterialModel = "M10×30", MaterialUnit = "个", FirstDeliveryOrderCode = "O-202612-001", QuoteStatus = NewDeliveryQuoteStatuses.Unquoted };
            var samplePlan = new PlanItem { Id = "plan-1", Type = PlanTypes.Purchase, Status = PlanStatuses.Running, SupplierId = "sup-1", SupplierName = "华东钢材", MaterialId = "mat-1", MaterialName = "内六角螺栓", MaterialModel = "M10×30", MaterialQuantity = 500m, MaterialUnit = "个" };

            Assert.NotNull(new MaterialListView
            {
                DataContext = new MaterialListViewModel(apiClient, session, dialogs, (_, _) => { })
            });
            Assert.NotNull(new MaterialEditorWindow(new MaterialEditorViewModel(apiClient, dialogs, sampleMaterial)));
            Assert.NotNull(new MaterialPriceHistoryWindow(apiClient, sampleMaterial, null, allowDelete: true));

            using var quoteListVm = new MaterialQuoteListViewModel(apiClient, dialogs, (_, _) => { });
            Assert.NotNull(new MaterialQuoteListView { DataContext = quoteListVm });
            Assert.NotNull(new MaterialQuoteEditorWindow(new MaterialQuoteEditorViewModel(apiClient, dialogs, sampleDelivery, null)));
            Assert.NotNull(new RebuildTaskWindow(apiClient, new MaterialDeliveryRebuildTask { Id = "task-1", Status = RebuildTaskStatuses.Success, OrderCount = 10, DeliveryCount = 4 }));

            Assert.NotNull(new PlanListView
            {
                DataContext = new PlanListViewModel(apiClient, session, dialogs, (_, _) => { })
            });
            Assert.NotNull(new PlanEditorWindow(new PlanEditorViewModel(apiClient, dialogs, samplePlan)));

            Assert.NotNull(new ImageLibraryView
            {
                DataContext = new ImageLibraryViewModel(apiClient, dialogs, null, (_, _) => { })
            });
            Assert.NotNull(new ImageLibraryPickerWindow(new ImageLibraryPickerViewModel(apiClient, dialogs, scope: string.Empty)));

            // Phase 6 新增权限管理与系统配置 7 个主视图 + 全部弹窗
            var sampleUser = new AclUserItem { Id = "u-1", Name = "张三", Sex = "男", Mobile = "13800138000", DepartmentId = "d-1", DepartmentName = "管理部", RolesId = ["r-1"], RolesName = ["管理员"], Status = AclStatuses.Enabled };
            var sampleRole = new AclRoleItem { Id = "r-1", Name = "财务专员", Status = AclStatuses.Enabled };
            var sampleMenu = new MenuNode { Id = "m-1", Type = 1, SortId = 1, Path = "/acl", Name = "Acl", Meta = new MenuMeta { Title = "权限管理", Icon = "Setting" } };
            var sampleApi = new AclApiItem { Id = "a-1", Type = 1, SortId = 1, Name = "用户接口" };
            var sampleDept = new AclDepartmentItem { Id = "d-1", SortId = 1, Name = "总经办", Code = "HQ" };
            var sampleEntity = new OperatingEntityItem { Id = "oe-1", Code = "OE-001", Name = "诸城市双喜机械有限公司", ShortName = "双喜机械", TaxpayerType = TaxpayerTypes.GeneralTaxpayer, Status = OperatingEntityStatuses.Active, IsDefault = true };
            var sampleVersion = new AppVersionItem { Id = "v-1", Platform = AppVersionPlatforms.Android, VersionName = "2.2.0", VersionCode = 220, Title = "发现新版本 v2.2.0", ReleaseNotes = "优化体验", OriginalFileName = "ShuangxiWMS-2.2.0.apk", FileSize = 42_000_000, Sha256 = new string('a', 64), Status = AppVersionStatuses.Published };

            Assert.NotNull(new AclUserListView { DataContext = new AclUserListViewModel(apiClient, dialogs, (_, _) => { }) });
            Assert.NotNull(new AclUserEditorWindow(apiClient, sampleUser));
            Assert.NotNull(new AclUserRolesWindow(apiClient, sampleUser));

            Assert.NotNull(new AclRoleListView { DataContext = new AclRoleListViewModel(apiClient, session, dialogs, (_, _) => { }) });
            Assert.NotNull(new AclRoleEditorWindow(apiClient, sampleRole));
            Assert.NotNull(new RolePermissionTreeWindow(apiClient, sampleRole, RolePermissionTreeKind.Menus));
            Assert.NotNull(new RolePermissionTreeWindow(apiClient, sampleRole, RolePermissionTreeKind.Apis));

            Assert.NotNull(new AclMenuListView { DataContext = new AclMenuListViewModel(apiClient, session, dialogs, (_, _) => { }) });
            Assert.NotNull(new AclMenuEditorWindow(apiClient, [sampleMenu], sampleMenu, string.Empty));

            Assert.NotNull(new AclApiListView { DataContext = new AclApiListViewModel(apiClient, session, dialogs, (_, _) => { }) });
            Assert.NotNull(new AclApiEditorWindow(apiClient, [sampleApi], sampleApi, string.Empty, 1));

            Assert.NotNull(new AclDepartmentListView { DataContext = new AclDepartmentListViewModel(apiClient, session, dialogs, (_, _) => { }) });
            Assert.NotNull(new AclDepartmentEditorWindow(apiClient, [sampleDept], sampleDept, string.Empty));

            Assert.NotNull(new OperatingEntityListView { DataContext = new OperatingEntityListViewModel(apiClient, session, dialogs, (_, _) => { }) });
            Assert.NotNull(new OperatingEntityEditorWindow(apiClient, sampleEntity));

            Assert.NotNull(new AppVersionListView { DataContext = new AppVersionListViewModel(apiClient, session, dialogs, (_, _) => { }) });
            Assert.NotNull(new AppVersionEditorWindow(new AppVersionEditorViewModel(apiClient, dialogs, sampleVersion)));
            Assert.NotNull(new AppVersionQrWindow(sampleVersion, "https://wmsx.api.goexc.cn:1443/app/version/download?id=v-1&v=220"));

            var captureDir = Environment.GetEnvironmentVariable("WMS_CAPTURE_UI_DIR");
            if (!string.IsNullOrWhiteSpace(captureDir))
            {
                Directory.CreateDirectory(captureDir);
                var loginRoot = (FrameworkElement)loginWin.Content;
                loginWin.Content = null;
                loginRoot.DataContext = loginWin.DataContext;
                CaptureElement(loginRoot, 530, 652, Path.Combine(captureDir, "01_login.png"));

                var mainRoot = (FrameworkElement)mainWin.Content;
                mainWin.Content = null;
                mainRoot.DataContext = mainVm;
                mainRoot.Resources = mainWin.Resources;

                // 填充演示数据用于一体化纸单视觉检查
                mainVm.Navigate(NavSection.OutboundList);
                var demoOutbound1 = new OutboundOrderItem
                {
                    Id = "1", Code = "D-20261224-001", Status = OutboundStatuses.Dispatched, Type = OutboundTypes.Sale,
                    CustomerName = "诸城市双喜机械有限公司", OperatingEntityShortName = "双喜机械",
                    TotalAmount = 340m, DepartureTime = 1797955200, CreatorName = "张仓管", Remark = "送货前电话联系门卫",
                    Materials =
                    [
                        new OutboundOrderMaterial { Index = 1, MaterialId = "m1", Model = "M12×40", Name = "内六角圆柱头螺栓", Specification = "304不锈钢", Quantity = 200, Unit = "个", Price = 1.25m },
                        new OutboundOrderMaterial { Index = 2, MaterialId = "m2", Model = "M12", Name = "六角法兰面螺母", Specification = "304不锈钢", Quantity = 200, Unit = "个", Price = 0.45m }
                    ]
                };
                var demoOutbound2 = new OutboundOrderItem
                {
                    Id = "2", Code = "D-20261224-002", Status = OutboundStatuses.Signed, Type = OutboundTypes.Sale,
                    TaxMode = TaxModes.Included, CustomerName = "山东正时机械制造有限公司", OperatingEntityShortName = "双喜机械",
                    CarrierName = "顺丰快运", CarrierCost = 45m, OtherCost = 0m,
                    TotalAmount = 3280.50m, DepartureTime = 1797955200, ReceiptTime = 1798041600,
                    FinanceStatus = "pending_review", DeliveryChanged = true, DeliveryRemark = "现场少收 10 件",
                    CreatorName = "张仓管", DeliveredBy = "李司机",
                    DispatchMaterials = [new OutboundDispatchSnapshot { Index = 1, MaterialId = "m3", Name = "传动轴套", Model = "ZT-80", Specification = "45#钢调质", Unit = "套", Quantity = 60 }],
                    Materials =
                    [
                        new OutboundOrderMaterial { Index = 1, MaterialId = "m3", Model = "ZT-80", Name = "传动轴套", Specification = "45#钢调质", Quantity = 50, Unit = "套", Price = 65.61m }
                    ]
                };
                var demoOutPerms = new OutboundVoucherPermissions(true, true, true, true, true);
                mainVm.OutboundListVm.Orders.Add(new OutboundOrderRowVm(demoOutbound1, true, demoOutPerms));
                mainVm.OutboundListVm.Orders.Add(new OutboundOrderRowVm(demoOutbound2, true, demoOutPerms));
                mainVm.OutboundListVm.TotalCount = 2;
                CaptureElement(mainRoot, 1480, 920, Path.Combine(captureDir, "02_outbound_list.png"));
                CaptureElement(mainRoot, 1280, 760, Path.Combine(captureDir, "02_outbound_min_1280x760.png"));

                var demoInPerms = new InboundVoucherPermissions(true, true, true, true, true, true, true, true);
                mainVm.InboundListVm.Receipts.Add(new InboundReceiptRowVm(new InboundReceiptItem
                {
                    Id = "in-1", Code = "I-2612-001", Status = "已入库", Type = InboundTypes.Purchase,
                    SupplierName = "华东钢材有限公司", OperatingEntityShortName = "双喜机械",
                    ReceivingDate = 1798041600, FinanceStatus = InboundFinanceStatuses.PendingReview,
                    CreatorName = "王仓管", CreatedAt = 1798041600, Remark = "质检合格入库",
                    Materials =
                    [
                        new InboundMaterialItem { Index = 1, Id = "m1", Name = "热轧圆钢", Model = "Φ20", Specification = "45# 6米定尺", Unit = "吨", Quantity = 5m, Price = 0m }
                    ]
                }, true, demoInPerms));
                mainVm.InboundListVm.Receipts.Add(new InboundReceiptRowVm(new InboundReceiptItem
                {
                    Id = "in-2", Code = "I-2612-002", Status = "已入库", Type = InboundTypes.Purchase,
                    SupplierName = "青岛精密轴承厂", OperatingEntityShortName = "双喜机械",
                    CarrierName = "德邦物流", CarrierCost = 120m, OtherCost = 0m,
                    ReceivingDate = 1797955200, FinanceStatus = InboundFinanceStatuses.Approved,
                    TaxMode = TaxModes.Included, LedgerStatus = "posted", TotalAmount = 12450.00m,
                    LockFlags = ["reconciled"], CreatorName = "王仓管", CreatedAt = 1797955200,
                    ApprovedBy = "赵会计", ApprovedAt = 1798041600,
                    Materials =
                    [
                        new InboundMaterialItem { Index = 1, Id = "m2", Name = "深沟球轴承", Model = "6205-2RS", Specification = "P5级", Unit = "套", Quantity = 300m, Price = 41.5m, TaxMode = TaxModes.Included }
                    ]
                }, true, demoInPerms));
                mainVm.InboundListVm.Total = 2;
                var inboundPreview = new InboundListView { DataContext = mainVm.InboundListVm };
                CaptureElement(inboundPreview, 1224, 806, Path.Combine(captureDir, "02b_inbound_list.png"));
                CaptureElement(inboundPreview, 1024, 646, Path.Combine(captureDir, "02b_inbound_min_1280x760.png"));

                mainVm.Navigate(NavSection.FastDispatch);
                var demoCustomer = new CustomerItem { Id = "c1", Name = "诸城市双喜机械有限公司", Code = "C001", DefaultTaxMode = TaxModes.Included };
                mainVm.FastDispatchVm.FilteredCustomers.Add(demoCustomer);
                mainVm.FastDispatchVm.SelectedCustomer = demoCustomer;
                CaptureElement(mainRoot, 1360, 820, Path.Combine(captureDir, "03_dispatch_step1.png"));

                mainVm.FastDispatchVm.MaterialSearch.CompleteCustomerFrequentLoad(
                [
                    new OutboundCustomerMaterialItem
                    {
                        MaterialId = "m1", Model = "M12×40", Name = "内六角圆柱头螺栓", Specification = "304不锈钢", Unit = "个", DeliveryCount = 18
                    },
                    new OutboundCustomerMaterialItem
                    {
                        MaterialId = "m2", Model = "M10×30", Name = "外六角全牙螺栓", Specification = "8.8级发黑", Unit = "套", DeliveryCount = 6
                    }
                ]);
                var demoFreq = mainVm.FastDispatchVm.FrequentMaterials[0];
                mainVm.FastDispatchVm.ToggleFrequentMaterialCommand.Execute(demoFreq);
                mainVm.FastDispatchVm.GoToStepCommand.Execute("1");
                CaptureElement(mainRoot, 1360, 820, Path.Combine(captureDir, "04_dispatch_step2.png"));

                mainVm.FastDispatchVm.GoToStepCommand.Execute("2");
                CaptureElement(mainRoot, 1360, 820, Path.Combine(captureDir, "05_dispatch_step3.png"));

                mainVm.Navigate(NavSection.FastReceipt);
                mainVm.FastReceiptVm.FilteredCustomers.Add(demoCustomer);
                mainVm.FastReceiptVm.SelectedCustomer = demoCustomer;
                mainVm.FastReceiptVm.OrderCode = "O-202612-088";
                mainVm.FastReceiptVm.MaterialSearch.CompleteCustomerFrequentLoad(
                [
                    demoFreq.Item
                ]);
                mainVm.FastReceiptVm.MaterialSearch.IsFullCatalogMode = true;
                mainVm.FastReceiptVm.MaterialSearch.TotalCount = 46;
                mainVm.FastReceiptVm.MaterialSearch.Items.Clear();
                mainVm.FastReceiptVm.MaterialSearch.Items.Add(new FrequentMaterialOptionVm(demoFreq.Item, true));
                mainVm.FastReceiptVm.MaterialSearch.Items.Add(new FrequentMaterialOptionVm(new MaterialItem
                {
                    Id = "m3", Model = "M12×60", Name = "内六角圆柱头螺栓", Specification = "304不锈钢", Material = "SUS304", Unit = "个"
                }, false));
                mainVm.FastReceiptVm.AddFrequentMaterialCommand.Execute(demoFreq.Item);
                mainVm.FastReceiptVm.GoToStepCommand.Execute("1");
                CaptureElement(mainRoot, 1360, 820, Path.Combine(captureDir, "05b_fast_receipt_step2.png"));
                mainVm.FastReceiptVm.Lines[0].Quantity = 500;
                mainVm.FastReceiptVm.Lines[0].Price = 2.40m;
                mainVm.FastReceiptVm.Lines[0].ReferenceHint = "历史价 ¥2.4";
                mainVm.FastReceiptVm.GoToStepCommand.Execute("2");
                CaptureElement(mainRoot, 1360, 820, Path.Combine(captureDir, "06_fast_receipt_step3.png"));
            }
        });
    }

    private static void CaptureElement(FrameworkElement element, int width, int height, string outputPath)
    {
        var host = new Grid { Width = width, Height = height, Background = new SolidColorBrush(Color.FromRgb(244, 248, 247)) };
        if (element.Parent is Panel oldPanel) oldPanel.Children.Remove(element);
        else if (element.Parent is ContentControl oldCc) oldCc.Content = null;
        else if (element.Parent is Decorator oldDec) oldDec.Child = null;
        host.Children.Add(element);

        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(host);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(outputPath);
        encoder.Save(fs);
    }

    private static IEnumerable<T> FindLogicalChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent))
        {
            if (child is T match)
            {
                yield return match;
            }
            if (child is DependencyObject dep)
            {
                foreach (var descendant in FindLogicalChildren<T>(dep))
                {
                    yield return descendant;
                }
            }
        }
    }

    [Fact]
    public void PrintPreviewWindowsEnforceMinWidthSoPrinterPropertiesButtonNeverWraps()
    {
        wpf.Run(() =>
        {
            var handler = new StubHttpMessageHandler((_, _) =>
                Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() })));
            using var http = new HttpClient(handler);
            var apiClient = new WmsApiClient(http);
            var sessionManager = new SessionManager(apiClient, new InMemoryConfigStore(), new InMemorySessionStore());
            var dialogs = new FakeDialogService();
            var sampleOrder = new OutboundOrderItem
            {
                Id = "65f000000000000000000001",
                Code = "O-202612-001",
                Type = "销售出库",
                Status = OutboundStatuses.Dispatched,
                CustomerName = "诸城机械客户"
            };

            static void AssertToolbarSingleRowAtMinSize(Window window, string windowName)
            {
                Assert.True(window.Width >= window.MinWidth, $"{windowName}: Width ({window.Width}) 应不小于 MinWidth ({window.MinWidth})");
                Assert.True(window.Height >= window.MinHeight, $"{windowName}: Height ({window.Height}) 应不小于 MinHeight ({window.MinHeight})");

                var toolbar = Assert.IsType<WrapPanel>(window.FindName("SettingsToolbarPanel"));
                var propsBtn = Assert.IsType<Button>(window.FindName("PrinterPropertiesButton"));
                var root = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
                window.Content = null;

                // 扣除 16px 模拟 Win32 非客户区边框后按 MinWidth 排版，确认「打印机属性…」按钮与首项处于同一行不换行
                var clientWidth = Math.Max(320d, window.MinWidth - 16d);
                var clientHeight = Math.Max(320d, window.MinHeight - 16d);
                var host = new Grid { Width = clientWidth, Height = clientHeight };
                host.Children.Add(root);
                host.Measure(new Size(clientWidth, clientHeight));
                host.Arrange(new Rect(0, 0, clientWidth, clientHeight));
                host.UpdateLayout();

                var firstItem = Assert.IsAssignableFrom<FrameworkElement>(toolbar.Children[0]);

                var firstTop = firstItem.TranslatePoint(new Point(0, 0), toolbar).Y;
                var btnTop = propsBtn.TranslatePoint(new Point(0, 0), toolbar).Y;
                var btnRight = propsBtn.TranslatePoint(new Point(propsBtn.ActualWidth, 0), toolbar).X;

                Assert.True(
                    Math.Abs(btnTop - firstTop) <= 4d,
                    $"{windowName} 在最小宽度 {window.MinWidth}（客户区 {clientWidth}）下「打印机属性…」按钮发生换行：firstTop={firstTop:F1}, btnTop={btnTop:F1}, toolbarWidth={toolbar.ActualWidth:F1}");
                Assert.True(
                    btnRight <= toolbar.ActualWidth + 1d,
                    $"{windowName} 「打印机属性…」按钮超出工具栏右边界：btnRight={btnRight:F1}, toolbarWidth={toolbar.ActualWidth:F1}");
            }

            var doc = new DeliveryPrintDocument(sampleOrder, [], "双喜机械");
            var deliveryWin = new DeliveryPrintPreviewWindow(new DeliveryPrintPreviewViewModel(sessionManager, dialogs, doc));
            Assert.True(deliveryWin.MinWidth >= 1220d);
            AssertToolbarSingleRowAtMinSize(deliveryWin, nameof(DeliveryPrintPreviewWindow));

            var reportDoc = OutboundReportBuilder.BuildPrintDocument(
                OutboundReportBuilder.Analyze([]),
                OutboundReportViewMode.ByMaterial,
                "双喜机械",
                "测试客户",
                "2026-12-01",
                "2026-12-25");
            var reportWin = new ReportPrintPreviewWindow(new ReportPrintPreviewViewModel(sessionManager, dialogs, reportDoc));
            AssertToolbarSingleRowAtMinSize(reportWin, nameof(ReportPrintPreviewWindow));
        });
    }
}
