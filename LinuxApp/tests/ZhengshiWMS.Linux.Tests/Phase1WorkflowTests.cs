using Avalonia.Headless.XUnit;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Core.Storage;
using ZhengshiWMS.Linux.App.Modules.Acl;
using ZhengshiWMS.Linux.App.Modules.Finance;
using ZhengshiWMS.Linux.App.Modules.Home;
using ZhengshiWMS.Linux.App.Modules.Inbound;
using ZhengshiWMS.Linux.App.Modules.Materials;
using ZhengshiWMS.Linux.App.Modules.Outbound;
using ZhengshiWMS.Linux.App.Modules.Partners;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;
using ZhengshiWMS.Linux.App.ViewModels;
using ZhengshiWMS.Linux.App.Views;
using ZhengshiWMS.Linux.App.Views.Dialogs;
using ZhengshiWMS.Linux.Infrastructure.Export;
using ZhengshiWMS.Linux.Infrastructure.Printing;
using ZhengshiWMS.Linux.Infrastructure.Storage;

namespace ZhengshiWMS.Linux.Tests;

internal sealed class FakeDialogService : ILinuxDialogService
{
    public List<string> Warnings { get; } = [];
    public Task ShowInfoAsync(string title, string message) => Task.CompletedTask;
    public Task ShowWarningAsync(string title, string message) { Warnings.Add($"{title}:{message}"); return Task.CompletedTask; }
    public Task ShowErrorAsync(string title, string message) { Warnings.Add($"ERR:{title}:{message}"); return Task.CompletedTask; }
    public Task<bool> ConfirmAsync(string title, string message, bool warning = false) => Task.FromResult(true);
    public Task<LinuxTaxConfirmResult> ShowTaxConfirmAsync(LinuxTaxConfirmRequest request) => Task.FromResult(new LinuxTaxConfirmResult(true));
    public Task<IReadOnlyList<string>?> PickImageFilesAsync(string title = "") => Task.FromResult<IReadOnlyList<string>?>(null);
    public Task<string?> PickFileAsync(string title, IReadOnlyList<string> patterns, string fileTypeLabel) => Task.FromResult<string?>(null);
    public Task<string?> PickSaveFileAsync(string title, string defaultFileName, string extension, string fileTypeLabel) => Task.FromResult<string?>(null);
    public Task<IReadOnlyList<MaterialItem>?> PickMaterialsAsync(IReadOnlySet<string>? existingMaterialIds = null) => Task.FromResult<IReadOnlyList<MaterialItem>?>(null);
    public Task<bool> ShowConfirmReceiptDialogAsync(OutboundOrderItem order) => Task.FromResult(false);
    public Task ShowDeliveryPrintPreviewAsync(DeliveryPrintDocument document) => Task.CompletedTask;
    public Task ShowOrderQrCodeAsync(OutboundOrderItem order, Func<Task>? onPrintRequested = null) => Task.CompletedTask;
    public Task ShowAttachmentsAsync(string title, IReadOnlyList<string> references, int startIndex = 0) => Task.CompletedTask;
    public Task<bool> ShowChangePasswordDialogAsync() => Task.FromResult(false);
    public Task<string?> ShowQuickSearchDialogAsync(IReadOnlyList<QuickSearchEntry> entries) => Task.FromResult<string?>(null);
    public Task ShowPhase0DiagnosticsAsync() => Task.CompletedTask;
    public Task<string?> PromptTextAsync(
        string title,
        string prompt,
        string? placeholder = null,
        string confirmButtonText = "确 认",
        bool required = true,
        string requiredMessage = "内容不能为空",
        int maxLength = 300,
        string? initialValue = null) => Task.FromResult<string?>("测试原因");
    public Task<bool> ShowOutboundFinanceApproveDialogAsync(OutboundOrderItem order, bool canEditCustomer = false) => Task.FromResult(false);
    public Task<bool> ShowOutboundReviseDialogAsync(OutboundOrderItem order) => Task.FromResult(false);
    public Task<bool> ShowOutboundCorrectDialogAsync(OutboundOrderItem order, bool canEditCustomer = false) => Task.FromResult(false);
    public Task<bool> ShowDocumentLockDialogAsync(
        string docLabel,
        IReadOnlyList<string> ids,
        IReadOnlyList<string> codes,
        bool isUnlock,
        Func<DocumentLockRequest, CancellationToken, Task> submitAction) => Task.FromResult(false);
    public Task<bool> ShowOutboundRemoveDialogAsync(OutboundOrderItem order) => Task.FromResult(false);
    public Task ShowReportPrintPreviewAsync(ReportPrintDocument document) => Task.CompletedTask;
    public Task<bool> ShowInboundQuickDialogAsync(InboundReceiptItem? editingReceipt = null) => Task.FromResult(false);
    public Task<bool> ShowInboundFastDialogAsync(bool canEditSupplier = false, bool canEditCustomer = false) => Task.FromResult(false);
    public Task<bool> ShowInboundFinanceApproveDialogAsync(InboundReceiptItem receipt, bool canEditSupplier = false, bool canEditCustomer = false) => Task.FromResult(false);
    public Task<bool> ShowInboundReviseDialogAsync(InboundReceiptItem receipt) => Task.FromResult(false);
    public Task<bool> ShowInboundCorrectDialogAsync(InboundReceiptItem receipt) => Task.FromResult(false);
    public Task ShowInboundRecordDialogAsync(InboundReceiptItem receipt, bool canViewPrice) => Task.CompletedTask;
    public Task<bool> ShowInboundRemoveDialogAsync(InboundReceiptItem receipt) => Task.FromResult(false);
    public Task<bool> ShowCustomerEditDialogAsync(CustomerItem? editing = null) => Task.FromResult(false);
    public Task<bool> ShowSupplierEditDialogAsync(SupplierItem? editing = null) => Task.FromResult(false);
    public Task<bool> ShowCarrierEditDialogAsync(CarrierItem? editing = null) => Task.FromResult(false);
    public Task<bool> ShowPartnerLedgerDialogAsync(PartnerLedgerTarget target) => Task.FromResult(false);
    public Task<bool> ShowAcceptanceEditDialogAsync(CustomerAcceptanceItem? editing = null) => Task.FromResult(false);
    public Task<bool> ShowAcceptanceRedeemDialogAsync(CustomerAcceptanceItem item) => Task.FromResult(false);
    public Task<bool> ShowCustomerInvoiceEditDialogAsync(CustomerInvoiceItem? editing = null) => Task.FromResult(false);
    public Task<bool> ShowSupplierInvoiceEditDialogAsync(SupplierInvoiceItem? editing = null) => Task.FromResult(false);
    public Task<bool> ShowInvoiceOpeningDialogAsync(string side, InvoiceReconciliationPartner partner) => Task.FromResult(false);
    public Task<bool> ShowMaterialEditDialogAsync(MaterialItem? editing = null) => Task.FromResult(false);
    public Task ShowMaterialPricesDialogAsync(MaterialItem material, bool canEdit) => Task.CompletedTask;
    public Task<bool> ShowMaterialQuoteEditDialogAsync(NewCustomerMaterialItem? delivery, MaterialQuoteItem? existing) => Task.FromResult(false);
    public Task<bool> ShowPlanEditDialogAsync(PlanItem? editing = null) => Task.FromResult(false);
    public Task<bool> ShowAclCheckListDialogAsync(string title, string subtitle, IEnumerable<AclCheckOptionVm> options, Func<IReadOnlyList<string>, Task> saveAction) => Task.FromResult(false);
    public Task<bool> ShowAclUserEditDialogAsync(AclUserItem? editing = null) => Task.FromResult(false);
    public Task<bool> ShowAclNodeEditDialogAsync(AclTreeKind kind, string parentId, MenuNode? menu, AclApiItem? api, AclDepartmentItem? dept) => Task.FromResult(false);
    public Task<bool> ShowOperatingEntityEditDialogAsync(OperatingEntityItem? editing = null) => Task.FromResult(false);
    public Task<bool> ShowAppVersionEditDialogAsync(AppVersionItem? editing = null) => Task.FromResult(false);
}

internal sealed class FakeClipboardService : IClipboardService
{
    public string? LastText { get; private set; }
    public void SetText(string text) => LastText = text;
}

[Collection("AvaloniaHeadless")]
public sealed class Phase1WorkflowTests
{
    private static UserSession CreateSampleSession(params string[] buttons) => new()
    {
        ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
        Login = new LoginData
        {
            Name = "张仓管",
            Mobile = "13800138000",
            DepartmentName = "仓储部",
            CompanyName = "昆山正时精密五金有限公司",
            Token = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.test",
            Exp = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()
        },
        Profile = new UserProfile
        {
            Name = "张仓管",
            Mobile = "13800138000",
            DepartmentName = "仓储部",
            CompanyName = "昆山正时精密五金有限公司"
        },
        Permissions = new AccountPermissions
        {
            Buttons = buttons.Select(b => new ButtonPermission { Perms = b }).ToList(),
            Menus =
            [
                new MenuNode
                {
                    Path = "/outbound",
                    Meta = new MenuMeta { Title = "出库管理" },
                    Children =
                    [
                        new MenuNode { Path = "/outbound/receipt", Meta = new MenuMeta { Title = "出库单管理" } },
                        new MenuNode { Path = "/outbound/report", Meta = new MenuMeta { Title = "出库报表" } }
                    ]
                },
                new MenuNode
                {
                    Path = "/finance",
                    Meta = new MenuMeta { Title = "客户财务" },
                    Children =
                    [
                        new MenuNode { Path = "/finance/acceptance", Meta = new MenuMeta { Title = "客户承兑" } }
                    ]
                }
            ]
        }
    };

    [Fact]
    public void OutboundOrderRowVm_EnforcesStrictPriceIsolation_AndMutuallyExclusiveButtons()
    {
        var dispatchedOrder = new OutboundOrderItem
        {
            Code = "CK20261231001",
            Type = OutboundTypes.Sale,
            Status = OutboundStatuses.Dispatched,
            CustomerName = "示例客户",
            TotalAmount = 1234.567m,
            Materials =
            [
                new OutboundOrderMaterial { Name = "螺钉", Model = "M8", Quantity = 100m, Price = 12.3456m }
            ]
        };

        var warehousePerms = new OutboundVoucherPermissions(
            CanViewPrice: false,
            CanEditUnsigned: true,
            CanReceipt: true,
            CanFinanceApprove: false,
            CanDelete: false);

        using var warehouseRow = new OutboundOrderRowVm(dispatchedOrder, warehousePerms);
        Assert.False(warehouseRow.CanViewPrice);
        Assert.Equal("—", warehouseRow.TotalAmountCurrencyText);
        Assert.Equal(string.Empty, warehouseRow.ChineseUpperText);
        Assert.True(warehouseRow.ShowReceiptButton);
        Assert.True(warehouseRow.ShowEditButton);
        Assert.False(warehouseRow.ShowFinanceApproveButton);
        Assert.False(warehouseRow.ShowReviseButton);
        Assert.False(warehouseRow.ShowDeleteButton);
        Assert.Equal(string.Empty, warehouseRow.MaterialRows[0].UnitPriceText);
        Assert.Equal(string.Empty, warehouseRow.MaterialRows[0].LineAmountText);

        var financePerms = new OutboundVoucherPermissions(
            CanViewPrice: true,
            CanEditUnsigned: false,
            CanReceipt: false,
            CanFinanceApprove: true,
            CanDelete: true);

        using var financeRow = new OutboundOrderRowVm(dispatchedOrder, financePerms);
        Assert.True(financeRow.CanViewPrice);
        Assert.Contains("1,234.567", financeRow.TotalAmountCurrencyText);
        Assert.NotEmpty(financeRow.ChineseUpperText);
        Assert.False(financeRow.ShowReceiptButton);
        Assert.True(financeRow.ShowDeleteButton);

        var signedPendingFinance = new OutboundOrderItem
        {
            Code = "CK20261231002",
            Type = OutboundTypes.Sale,
            Status = OutboundStatuses.Signed,
            FinanceStatus = "pending_review",
            CustomerName = "示例客户",
            TotalAmount = 500m
        };
        using var pendingRow = new OutboundOrderRowVm(signedPendingFinance, financePerms);
        Assert.True(pendingRow.ShowFinanceApproveButton);
        Assert.False(pendingRow.ShowReviseButton);
        Assert.True(pendingRow.ShowCorrectButton);
        Assert.True(pendingRow.ShowLockButton);
        Assert.False(pendingRow.ShowUnlockButton);

        var signedApprovedLocked = new OutboundOrderItem
        {
            Code = "CK20261231003",
            Type = OutboundTypes.Sale,
            Status = OutboundStatuses.Signed,
            FinanceStatus = "approved",
            LockFlags = ["manual"],
            CustomerName = "示例客户",
            TotalAmount = 500m
        };
        using var lockedRow = new OutboundOrderRowVm(signedApprovedLocked, financePerms);
        Assert.False(lockedRow.ShowFinanceApproveButton);
        Assert.True(lockedRow.ShowReviseButton);
        Assert.False(lockedRow.ShowLockButton);
        Assert.True(lockedRow.ShowUnlockButton);
    }

    [Fact]
    public void SidebarBuilder_GuaranteesHomeFirst_AndMarksPhase3Routes()
    {
        var session = CreateSampleSession(PermissionCodes.OutboundList, PermissionCodes.OutboundDispatch);
        var tree = SidebarNavItemVm.BuildSidebarTree(
            session.NormalizedMenus,
            ensureOutboundEntry: true,
            isImplementedChecker: r => r is RoutePaths.Home or RoutePaths.OutboundReceipt or RoutePaths.OutboundDispatch or RoutePaths.OutboundFastReceipt or RoutePaths.OutboundReport);

        Assert.NotEmpty(tree);
        Assert.Equal(RoutePaths.Home, tree[0].RoutePath);
        Assert.True(tree[0].IsImplemented);

        var outboundGroup = tree.FirstOrDefault(x => x.RoutePath == "/outbound");
        Assert.NotNull(outboundGroup);
        Assert.True(outboundGroup!.IsGroup);
        var receiptNode = outboundGroup.Children.First(c => c.RoutePath == RoutePaths.OutboundReceipt);
        var reportNode = outboundGroup.Children.First(c => c.RoutePath == RoutePaths.OutboundReport);
        Assert.True(receiptNode.IsImplemented);
        Assert.True(reportNode.IsImplemented);

        var financeLeaf = tree.FirstOrDefault(x => x.RoutePath == RoutePaths.FinanceAcceptance);
        Assert.NotNull(financeLeaf);
        Assert.False(financeLeaf!.IsImplemented);
        Assert.Equal("规划中", financeLeaf.BadgeText);
    }

    [AvaloniaFact]
    public async Task LoginWindow_And_MainWindow_RenderAllPhase1ViewsInHeadless()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"zhengshi-p1-headless-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            using var http = new HttpClient();
            var apiClient = new WmsApiClient(http);
            var cfgStore = new LinuxJsonAppConfigStore(Path.Combine(tempDir, "cfg.json"));
            var sessStore = new LinuxSessionStore(Path.Combine(tempDir, "sess.dat"), allowSecretService: false);
            var sessionManager = new SessionManager(apiClient, cfgStore, sessStore);
            var workflowService = new OutboundWorkflowService(apiClient);
            var dialogs = new FakeDialogService();

            // 1. LoginWindow 渲染冒烟
            var loginVm = new LoginViewModel(sessionManager, "请登录测试");
            var loginWin = new LoginWindow(loginVm);
            loginWin.Show();
            Assert.True(loginWin.IsVisible);
            loginWin.Close();

            // 2. MainWindow 全 Phase 1 页面导航切换冒烟（Home -> Outbound -> FastDispatch -> FastReceipt -> ComingSoon）
            var session = CreateSampleSession(
                PermissionCodes.OutboundList,
                PermissionCodes.OutboundDispatch,
                PermissionCodes.OutboundReceipt,
                PermissionCodes.OutboundFast);

            var excelExporter = new LinuxExcelReportExporter();
            var clipboard = new FakeClipboardService();
            using var mainVm = new MainViewModel(session, sessionManager, apiClient, workflowService, excelExporter, clipboard, dialogs);
            var mainWin = new MainWindow(mainVm, allowMinimizeToTray: false);
            mainWin.Show();
            Assert.True(mainWin.IsVisible);
            Assert.IsType<HomeViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.OutboundReceipt, bypassGuard: true);
            Assert.IsType<OutboundListViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.OutboundDispatch, bypassGuard: true);
            Assert.IsType<FastDispatchViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.OutboundFastReceipt, bypassGuard: true);
            Assert.IsType<FastReceiptViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.OutboundReport, bypassGuard: true);
            Assert.IsType<OutboundReportViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.InboundReceipt, bypassGuard: true);
            Assert.IsType<InboundListViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.InboundReport, bypassGuard: true);
            Assert.IsType<InboundReportViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.FinanceAcceptance, bypassGuard: true);
            Assert.IsType<AcceptanceListViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.MaterialList, bypassGuard: true);
            Assert.IsType<MaterialListViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync("/future/unknown-route", bypassGuard: true);
            Assert.IsType<ModuleComingSoonViewModel>(mainVm.CurrentViewModel);

            // 3. DeliveryPrintPreviewWindow 冒烟
            var sampleDoc = SkiaDeliveryPrintEngine.CreateSampleDocument();
            using var printVm = new DeliveryPrintPreviewViewModel(sampleDoc, sessionManager, dialogs);
            var printWin = new DeliveryPrintPreviewWindow(printVm);
            printWin.Show();
            Assert.True(printWin.IsVisible);
            Assert.NotNull(printVm.PreviewBitmap);
            printWin.Close();

            mainWin.CloseWithoutPrompt();
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
