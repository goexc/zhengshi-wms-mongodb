using Avalonia.Headless.XUnit;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Finance;
using ZhengshiWMS.Linux.App.Modules.Partners;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.ViewModels;
using ZhengshiWMS.Linux.App.Views;
using ZhengshiWMS.Linux.Infrastructure.Export;
using ZhengshiWMS.Linux.Infrastructure.Storage;

namespace ZhengshiWMS.Linux.Tests;

[Collection("AvaloniaHeadless")]
public sealed class Phase4WorkflowTests
{
    [Fact]
    public void InvoiceEditViewModel_AutoCalculatesExclTaxAndTaxAmount_WithDecimalPrecision()
    {
        using var http = new HttpClient();
        var api = new WmsApiClient(http);
        var dialogs = new FakeDialogService();

        var vm = new InvoiceEditViewModel(api, dialogs, (CustomerInvoiceItem?)null);
        vm.SelectedTaxRate = 13m;
        vm.TotalAmountText = "11300";
        Assert.Equal("10000.00", vm.AmountExclTaxText);
        Assert.Equal("1300.00", vm.TaxAmountText);

        // 红字负数发票同样精确反算
        vm.TotalAmountText = "-565";
        Assert.Equal("-500.00", vm.AmountExclTaxText);
        Assert.Equal("-65.00", vm.TaxAmountText);

        // 切换到 0% 税率
        vm.SelectedTaxRate = 0m;
        Assert.Equal("-565.00", vm.AmountExclTaxText);
        Assert.Equal("0.00", vm.TaxAmountText);
    }

    [Fact]
    public void AcceptanceAndInvoiceRowVm_EnforceStatusMutuallyExclusiveActions()
    {
        var pendingAcc = new CustomerAcceptanceItem { Id = "a1", BillNumber = "CD001", Status = FinanceDocumentStatuses.Pending, Amount = 10000m };
        var pendingRow = new AcceptanceRowVm(pendingAcc, canEdit: true, canRedeem: true, canReverse: true, canVoid: true);
        Assert.True(pendingRow.ShowEdit);
        Assert.True(pendingRow.ShowRedeem);
        Assert.False(pendingRow.ShowReverse);
        Assert.True(pendingRow.ShowVoid);

        var redeemedAcc = new CustomerAcceptanceItem { Id = "a2", BillNumber = "CD002", Status = FinanceDocumentStatuses.Redeemed, Amount = 10000m };
        var redeemedRow = new AcceptanceRowVm(redeemedAcc, canEdit: true, canRedeem: true, canReverse: true, canVoid: true);
        Assert.False(redeemedRow.ShowEdit);
        Assert.False(redeemedRow.ShowRedeem);
        Assert.True(redeemedRow.ShowReverse);
        Assert.False(redeemedRow.ShowVoid);

        var voidedInv = new CustomerInvoiceItem { Id = "i1", InvoiceNumber = "FP001", Status = FinanceDocumentStatuses.Voided, TotalAmount = 1130m };
        var voidedRow = new InvoiceRowVm(voidedInv, canEdit: true, canVoid: true);
        Assert.False(voidedRow.ShowEdit);
        Assert.False(voidedRow.ShowVoid);
    }

    [AvaloniaFact]
    public async Task Phase4PartnerAndFinancePages_AndDialogs_MountCleanlyInHeadless()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"zhengshi-p4-headless-{Guid.NewGuid():N}");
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
                Login = new LoginData { Name = "王财务", Mobile = "13900139000", CompanyName = "昆山正时精密五金有限公司", Token = "t", Exp = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds() },
                Profile = new UserProfile { Name = "王财务", Mobile = "13900139000", CompanyName = "昆山正时精密五金有限公司" },
                Permissions = new AccountPermissions
                {
                    Buttons =
                    [
                        new() { Perms = PermissionCodes.CustomerList },
                        new() { Perms = PermissionCodes.CustomerEdit },
                        new() { Perms = PermissionCodes.SupplierList },
                        new() { Perms = PermissionCodes.SupplierEdit },
                        new() { Perms = PermissionCodes.CarrierList },
                        new() { Perms = PermissionCodes.FinanceAcceptanceList },
                        new() { Perms = PermissionCodes.FinanceInvoiceList },
                        new() { Perms = PermissionCodes.FinanceSupplierInvoiceList },
                        new() { Perms = PermissionCodes.FinanceReconciliationList },
                        new() { Perms = PermissionCodes.FinanceReconciliationOpening }
                    ]
                }
            };

            // 1. 验证全部 7 个 Phase 4 页面在 MainWindow 内无缝导航与渲染
            using var mainVm = new MainViewModel(session, sessionManager, apiClient, workflowService, excelExporter, clipboard, dialogs);
            var mainWin = new MainWindow(mainVm, allowMinimizeToTray: false);
            mainWin.Show();

            await mainVm.NavigateToRouteAsync(RoutePaths.PartnerCustomer, bypassGuard: true);
            Assert.IsType<CustomerListViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.PartnerSupplier, bypassGuard: true);
            Assert.IsType<SupplierListViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.PartnerCarrier, bypassGuard: true);
            Assert.IsType<CarrierListViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.FinanceAcceptance, bypassGuard: true);
            Assert.IsType<AcceptanceListViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.FinanceInvoice, bypassGuard: true);
            Assert.IsType<CustomerInvoiceListViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.FinanceSupplierInvoice, bypassGuard: true);
            Assert.IsType<SupplierInvoiceListViewModel>(mainVm.CurrentViewModel);

            await mainVm.NavigateToRouteAsync(RoutePaths.FinanceInvoiceReconciliation, bypassGuard: true);
            Assert.IsType<InvoiceReconciliationViewModel>(mainVm.CurrentViewModel);

            // 2. 验证全部 5 个 Phase 4 弹窗无头挂载
            var editWin = new PartnerEditWindow(new PartnerEditViewModel(apiClient, new CustomerItem { Id = "c1", Code = "KH01", Name = "苏州测试客户" }));
            editWin.Show();
            Assert.True(editWin.IsVisible);
            editWin.Close();

            var ledgerWin = new PartnerLedgerWindow(new PartnerLedgerViewModel(apiClient, dialogs,
                new PartnerLedgerTarget(PartnerKind.Customer, "c1", "苏州测试客户", "KH01", 5000m, 0m, true)));
            ledgerWin.Show();
            Assert.True(ledgerWin.IsVisible);
            ledgerWin.Close();

            var accItem = new CustomerAcceptanceItem { Id = "a1", CustomerId = "c1", CustomerName = "苏州测试客户", BillNumber = "CD20261201", Amount = 10000m, Status = FinanceDocumentStatuses.Pending };
            var accEditWin = new AcceptanceEditWindow(new AcceptanceEditViewModel(apiClient, dialogs, accItem));
            accEditWin.Show();
            Assert.True(accEditWin.IsVisible);
            accEditWin.Close();

            var accRedeemWin = new AcceptanceRedeemWindow(new AcceptanceRedeemViewModel(apiClient, dialogs, accItem));
            accRedeemWin.Show();
            Assert.True(accRedeemWin.IsVisible);
            accRedeemWin.Close();

            var invEditWin = new InvoiceEditWindow(new InvoiceEditViewModel(apiClient, dialogs, (SupplierInvoiceItem?)null));
            invEditWin.Show();
            Assert.True(invEditWin.IsVisible);
            invEditWin.Close();

            var openingWin = new InvoiceOpeningWindow(new InvoiceOpeningViewModel(apiClient, FinanceDocumentStatuses.SideCustomer,
                new InvoiceReconciliationPartner { PartnerId = "c1", PartnerName = "苏州测试客户", OpeningBalance = 1234.56m }));
            openingWin.Show();
            Assert.True(openingWin.IsVisible);
            openingWin.Close();

            mainWin.CloseWithoutPrompt();
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
