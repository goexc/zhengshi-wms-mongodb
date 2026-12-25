using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Xunit;
using ZhengshiWMS.App.Modules.Finance;
using ZhengshiWMS.App.Modules.Partners;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Infrastructure.Export;

namespace ZhengshiWMS.Tests;

public sealed class Phase4PartnerFinanceTests
{
    private static UserSession CreateFullFinanceSession() => new()
    {
        ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
        Login = new LoginData { Name = "测试财务", Mobile = "13900002222", Token = "tok" },
        Profile = new UserProfile { Name = "测试财务", DepartmentName = "财务部", CompanyName = "正时机械" },
        Permissions = new AccountPermissions
        {
            Buttons =
            [
                new ButtonPermission { Perms = PermissionCodes.CustomerList },
                new ButtonPermission { Perms = PermissionCodes.CustomerEdit },
                new ButtonPermission { Perms = PermissionCodes.CustomerStatus },
                new ButtonPermission { Perms = PermissionCodes.CustomerDelete },
                new ButtonPermission { Perms = PermissionCodes.SupplierList },
                new ButtonPermission { Perms = PermissionCodes.SupplierTransaction },
                new ButtonPermission { Perms = PermissionCodes.SupplierEdit },
                new ButtonPermission { Perms = PermissionCodes.SupplierStatus },
                new ButtonPermission { Perms = PermissionCodes.SupplierDelete },
                new ButtonPermission { Perms = PermissionCodes.CarrierList },
                new ButtonPermission { Perms = PermissionCodes.CarrierAdd },
                new ButtonPermission { Perms = PermissionCodes.CarrierTransaction },
                new ButtonPermission { Perms = PermissionCodes.CarrierEdit },
                new ButtonPermission { Perms = PermissionCodes.CarrierStatus },
                new ButtonPermission { Perms = PermissionCodes.CarrierDelete },
                new ButtonPermission { Perms = PermissionCodes.FinanceAcceptanceList },
                new ButtonPermission { Perms = PermissionCodes.FinanceAcceptanceAdd },
                new ButtonPermission { Perms = PermissionCodes.FinanceAcceptanceEdit },
                new ButtonPermission { Perms = PermissionCodes.FinanceAcceptanceRedeem },
                new ButtonPermission { Perms = PermissionCodes.FinanceAcceptanceReverse },
                new ButtonPermission { Perms = PermissionCodes.FinanceAcceptanceVoid },
                new ButtonPermission { Perms = PermissionCodes.FinanceInvoiceList },
                new ButtonPermission { Perms = PermissionCodes.FinanceInvoiceAdd },
                new ButtonPermission { Perms = PermissionCodes.FinanceInvoiceEdit },
                new ButtonPermission { Perms = PermissionCodes.FinanceInvoiceVoid },
                new ButtonPermission { Perms = PermissionCodes.FinanceSupplierInvoiceList },
                new ButtonPermission { Perms = PermissionCodes.FinanceSupplierInvoiceAdd },
                new ButtonPermission { Perms = PermissionCodes.FinanceSupplierInvoiceEdit },
                new ButtonPermission { Perms = PermissionCodes.FinanceSupplierInvoiceVoid },
                new ButtonPermission { Perms = PermissionCodes.FinanceReconciliationList },
                new ButtonPermission { Perms = PermissionCodes.FinanceReconciliationOpening },
            ]
        }
    };

    [Fact]
    public void FinanceDomainHelperComputesExactHalfUpTaxDatesDueAlertsAndExcel()
    {
        // Half-up 税额精确验证（如 100.05 * 13% = 13.0065 -> 13.01; 0.05 * 10% = 0.005 -> 0.01）
        Assert.Equal(13.01m, FinanceDomainHelper.ComputeInvoiceTax(100.05m, 13m));
        Assert.Equal(0.01m, FinanceDomainHelper.ComputeInvoiceTax(0.05m, 10m));
        Assert.Equal(113.06m, FinanceDomainHelper.ComputeInvoiceTotal(100.05m, 13.01m));

        // 超过 2 位小数必须拒绝
        var err = FinanceDomainHelper.ValidateInvoiceAmounts(100.005m, 13m, 13.00m, out _);
        Assert.NotNull(err);
        Assert.Null(FinanceDomainHelper.ValidateInvoiceAmounts(1000m, 13m, 130m, out var total));
        Assert.Equal(1130m, total);

        // 承兑日期链校验
        Assert.NotNull(FinanceDomainHelper.ValidateAcceptanceDates("2026-12-10", "2026-12-09", "2026-12-30"));
        Assert.NotNull(FinanceDomainHelper.ValidateAcceptanceDates("2026-12-10", "2026-12-10", "2026-12-09"));
        Assert.Null(FinanceDomainHelper.ValidateAcceptanceDates("2026-12-10", "2026-12-10", "2026-12-10"));

        // 到期提醒判定（固定北京时间 2026-12-25 12:00）
        var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.FromHours(8));
        var yesterdayUnix = BeijingTime.StartOfDayUnix(new DateTime(2026, 12, 24));
        var inThreeDaysUnix = BeijingTime.StartOfDayUnix(new DateTime(2026, 12, 28));
        var nextMonthUnix = BeijingTime.StartOfDayUnix(new DateTime(2027, 1, 20));
        Assert.Equal(AcceptanceDueAlertKind.Overdue, FinanceDomainHelper.EvaluateAcceptanceDueAlert(FinanceDocumentStatuses.Pending, yesterdayUnix, now));
        Assert.Equal(AcceptanceDueAlertKind.DueSoon, FinanceDomainHelper.EvaluateAcceptanceDueAlert(FinanceDocumentStatuses.Pending, inThreeDaysUnix, now));
        Assert.Equal(AcceptanceDueAlertKind.None, FinanceDomainHelper.EvaluateAcceptanceDueAlert(FinanceDocumentStatuses.Pending, nextMonthUnix, now));
        Assert.Equal(AcceptanceDueAlertKind.None, FinanceDomainHelper.EvaluateAcceptanceDueAlert(FinanceDocumentStatuses.Redeemed, yesterdayUnix, now));

        // 关联单号去重解析
        var codes = FinanceDomainHelper.ParseRelatedCodes("D-20261201-001，D-20261202-002\nD-20261201-001、D-20261203-003");
        Assert.Equal(["D-20261201-001", "D-20261202-002", "D-20261203-003"], codes);

        // 发票差额对账双工作表 Excel 导出真实写入
        var reconData = new InvoiceReconciliationData
        {
            Side = FinanceDocumentStatuses.SideSupplier,
            Summary = new InvoiceReconciliationSummary
            {
                PartnerCount = 1,
                TotalOpeningBalance = 1000m,
                TotalBusinessAmount = 5000m,
                TotalInvoiceAmount = 4200m,
                TotalClosingGap = 1800m,
                TotalUnpricedCount = 0
            },
            List =
            [
                new InvoiceReconciliationPartner
                {
                    PartnerId = "sup-1",
                    PartnerName = "华东钢材",
                    OperatingEntityShortName = "正时",
                    DefaultTaxMode = TaxModes.Included,
                    OpeningBalance = 1000m,
                    RangeStartBalance = 1000m,
                    PeriodBusinessAmount = 5000m,
                    PeriodInvoiceAmount = 4200m,
                    ClosingGap = 1800m,
                    Monthly =
                    [
                        new InvoiceReconciliationMonth { Month = "2026-12", BusinessAmount = 5000m, InvoiceAmount = 4200m, DeltaAmount = 800m, CumulativeGap = 1800m }
                    ]
                }
            ]
        };
        var sheets = FinanceDomainHelper.BuildReconciliationExportSheets(reconData, "2026-12-01", "2026-12-31", "正时");
        Assert.Equal(2, sheets.Count);
        var tmpFile = Path.Combine(Path.GetTempPath(), $"wms_recon_test_{Guid.NewGuid():N}.xlsx");
        try
        {
            new ClosedXmlReportExporter().ExportWorkbook(tmpFile, sheets);
            Assert.True(File.Exists(tmpFile));
            Assert.True(new FileInfo(tmpFile).Length > 1024);
        }
        finally
        {
            if (File.Exists(tmpFile)) File.Delete(tmpFile);
        }
    }

    [Fact]
    public async Task PartnerEditorValidatesAndSubmitsCustomerWithOpeningArAndDynamicIdLabel()
    {
        string? capturedBody = null;
        string? capturedPath = null;
        HttpMethod? capturedMethod = null;

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.OperatingEntityOptions)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[] { new { id = "oe-1", code = "OE-001", name = "正时机械", short_name = "正时", is_default = true, status = "active" } }
                });
            }
            capturedPath = req.RequestUri.AbsolutePath;
            capturedMethod = req.Method;
            capturedBody = await req.Content!.ReadAsStringAsync();
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { } });
        });

        using var http = new HttpClient(handler);
        var api = new WmsApiClient(http);
        var dialogs = new FakeDialogService();
        var vm = new PartnerEditorViewModel(api, dialogs, PartnerKind.Customer);

        await vm.InitializeAsync();
        Assert.Equal("oe-1", vm.SelectedOperatingEntityId);
        Assert.Equal("统一社会信用代码", vm.CreditIdLabel);

        vm.PartnerType = PartnerTypes.Personal;
        Assert.Equal("身份证号码", vm.CreditIdLabel);

        vm.Name = "张三五金";
        vm.Code = "CUST001";
        vm.LegalRepresentative = "张三";
        vm.UnifiedSocialCreditIdentifier = "370782199001011234";
        vm.Manager = "张三";
        vm.Contact = "13812345678";
        vm.OpeningReceivableText = "1234.5678";

        var savedFired = false;
        vm.Saved += () => savedFired = true;
        await vm.SubmitAsync();

        Assert.True(savedFired);
        Assert.Equal(HttpMethod.Post, capturedMethod);
        Assert.Equal(ApiRoutes.CustomerPage, capturedPath);
        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("张三五金", doc.RootElement.GetProperty("name").GetString());
        Assert.Equal("个人", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal(1234.5678m, doc.RootElement.GetProperty("receivable_balance").GetDecimal());
    }

    [Fact]
    public async Task PartnerEditorAllowsOptionalManagerAndContactAndStillValidatesNonEmptyMobile()
    {
        var submittedPayloads = new List<string>();
        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.OperatingEntityOptions)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = Array.Empty<object>()
                });
            }
            submittedPayloads.Add(await req.Content!.ReadAsStringAsync());
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { } });
        });

        using var http = new HttpClient(handler);
        var api = new WmsApiClient(http);
        var dialogs = new FakeDialogService();

        foreach (var kind in new[] { PartnerKind.Customer, PartnerKind.Supplier, PartnerKind.Carrier })
        {
            var vm = new PartnerEditorViewModel(api, dialogs, kind)
            {
                PartnerType = PartnerTypes.Enterprise,
                Name = $"可选联系{kind}",
                Code = $"CODE00{kind}",
                LegalRepresentative = "法人甲",
                UnifiedSocialCreditIdentifier = "91370000000000001X",
                Manager = "   ",
                Contact = ""
            };

            Assert.Null(vm.Validate());

            // 填写了非空但非法格式的联系方式仍需拦截
            vm.Contact = "12345";
            Assert.NotNull(vm.Validate());

            // 恢复留空即可正常提交
            vm.Contact = "   ";
            var saved = false;
            vm.Saved += () => saved = true;
            await vm.SubmitAsync();
            Assert.True(saved);
        }

        Assert.Equal(3, submittedPayloads.Count);
        foreach (var body in submittedPayloads)
        {
            using var doc = JsonDocument.Parse(body);
            Assert.Equal(string.Empty, doc.RootElement.GetProperty("manager").GetString());
            Assert.Equal(string.Empty, doc.RootElement.GetProperty("contact").GetString());
        }

        Assert.Equal("—", FinanceDomainHelper.FormatManagerContact("", ""));
        Assert.Equal("张经理", FinanceDomainHelper.FormatManagerContact("张经理", ""));
        Assert.Equal("13812345678", FinanceDomainHelper.FormatManagerContact("", "13812345678"));
        Assert.Equal("张经理 / 13812345678", FinanceDomainHelper.FormatManagerContact("张经理", "13812345678"));
    }

    [Fact]
    public async Task PartnerTransactionLocksFormAndReusesExactIdempotencyKeyAfterUncertain503()
    {
        var submittedKeys = new List<string>();
        var attempts = 0;

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == ApiRoutes.SupplierTransaction)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new { total = 0, payable_balance = 8000.0m, prepaid_balance = 0.0m, list = Array.Empty<object>() }
                });
            }
            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == ApiRoutes.SupplierTransaction)
            {
                attempts++;
                var body = await req.Content!.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                submittedKeys.Add(doc.RootElement.GetProperty("idempotency_key").GetString()!);
                if (attempts == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    {
                        Content = new StringContent("gateway timeout")
                    };
                }
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { } });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { } });
        });

        using var http = new HttpClient(handler);
        var api = new WmsApiClient(http);
        var dialogs = new FakeDialogService();
        var vm = new PartnerTransactionViewModel(api, dialogs, PartnerKind.Supplier, "sup-1", "华东钢材", 10000m, 0m, canAddTransaction: true, initialPreset: "payment");

        await vm.InitializeAsync();
        Assert.True(vm.IsAddPanelOpen);
        Assert.Equal(PartnerTransactionTypes.Payment, vm.SelectedTransactionType);

        vm.AmountText = "2000.5";
        vm.Remark = "网银结款";
        await vm.SubmitTransactionAsync();

        // 首次 503 必须锁定表单并保留幂等键，禁止自动重试
        Assert.Equal(1, attempts);
        Assert.True(vm.IsUncertainLocked);
        Assert.False(vm.CanEditFormFields);
        Assert.Contains("重试确认", vm.SubmitButtonText);

        // 用户手动重试确认：必须沿用同一个 idempotency_key
        await vm.SubmitTransactionAsync();
        Assert.Equal(2, attempts);
        Assert.Equal(submittedKeys[0], submittedKeys[1]);
        Assert.False(vm.IsUncertainLocked);
        Assert.True(vm.HasDataChanged);
    }

    [Fact]
    public async Task CustomerListRecountCallsPostRecountAndJumpPassesCustomerParameters()
    {
        var recountCalled = false;
        string? jumpedRoute = null;
        IReadOnlyDictionary<string, object?>? jumpedParams = null;

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == ApiRoutes.CustomerRecount)
            {
                recountCalled = true;
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { } }));
            }
            if (req.RequestUri!.AbsolutePath == ApiRoutes.CustomerPage)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[] { new { id = "cust-99", code = "C00099", name = "双喜机械", status = "活动", receivable_balance = 3200.5m, credit_balance = 0m } }
                    }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var api = new WmsApiClient(http);
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var session = CreateFullFinanceSession();
        var vm = new CustomerListViewModel(
            api,
            session,
            dialogs,
            (route, p) =>
            {
                jumpedRoute = route;
                jumpedParams = p;
                return Task.CompletedTask;
            },
            (_, _) => { });

        await vm.OnNavigatedToAsync(new NavigationRequest(RoutePaths.PartnerCustomer));
        Assert.Single(vm.Rows);

        await vm.RecountReceivablesAsync();
        Assert.True(recountCalled);

        await vm.JumpToAcceptanceCommand.ExecuteAsync(vm.Rows[0]);
        Assert.Equal(RoutePaths.FinanceAcceptance, jumpedRoute);
        Assert.Equal("cust-99", jumpedParams?["customer_id"]);
    }

    [Fact]
    public async Task AcceptanceRedeemSupportsLinkExistingPaymentAndPreservesIdempotencyKey()
    {
        string? redeemedTransactionId = null;
        string? redeemedKey = null;

        var handler = new StubHttpMessageHandler(async (req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == ApiRoutes.CustomerAcceptancePayments)
            {
                return StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[] { new { id = "tx-88", code = "CT-88", customer_id = "cust-1", amount = 50000m, time = 1798128000, remark = "银行转账", annex = Array.Empty<string>() } }
                    }
                });
            }
            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == ApiRoutes.CustomerAcceptanceRedeem)
            {
                var body = await req.Content!.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(body);
                redeemedTransactionId = doc.RootElement.GetProperty("transaction_id").GetString();
                redeemedKey = doc.RootElement.GetProperty("idempotency_key").GetString();
                return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { id = "acc-1", status = "redeemed", version = 2 } });
            }
            return StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { } });
        });

        using var http = new HttpClient(handler);
        var api = new WmsApiClient(http);
        var dialogs = new FakeDialogService();
        var acc = new CustomerAcceptanceItem
        {
            Id = "acc-1",
            CustomerId = "cust-1",
            CustomerName = "双喜机械",
            BillNumber = "CD-001",
            Amount = 50000m,
            ReceivedDate = BeijingTime.StartOfDayUnix(new DateTime(2026, 12, 1)),
            Version = 1,
            Status = FinanceDocumentStatuses.Pending
        };

        var vm = new AcceptanceRedeemViewModel(api, dialogs, acc);
        vm.IsLinkExistingMode = true;
        await vm.LoadCandidatePaymentsAsync();
        Assert.Single(vm.CandidatePayments);
        // 安全防误选：不自动默选首条人工回款，须人工显式确认勾选
        Assert.Null(vm.SelectedCandidatePayment);
        Assert.NotNull(vm.Validate());

        vm.SelectedCandidatePayment = vm.CandidatePayments[0];
        Assert.Equal("tx-88", vm.SelectedCandidatePayment?.Id);

        vm.RedemptionDateText = "2026-12-20";
        var ok = false;
        vm.Redeemed += () => ok = true;
        await vm.SubmitAsync();

        Assert.True(ok);
        Assert.Equal("tx-88", redeemedTransactionId);
        Assert.StartsWith("acceptance-redeem-", redeemedKey);
    }

    [Fact]
    public async Task InvoiceReconciliationAndMainViewModelRouteAllSevenPhase4Pages()
    {
        var requestedSides = new List<string>();
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == ApiRoutes.FinanceInvoiceReconciliation)
            {
                var q = req.RequestUri.Query;
                var side = q.Contains("side=customer") ? "customer" : "supplier";
                requestedSides.Add(side);
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        side,
                        summary = new { partner_count = 1, total_opening_balance = 500m, total_business_amount = 3000m, total_invoice_amount = 2000m, total_closing_gap = 1500m, total_unpriced_count = 2 },
                        list = new[]
                        {
                            new
                            {
                                partner_id = "p-1",
                                partner_name = side == "supplier" ? "华东钢材" : "双喜机械",
                                default_tax_mode = "tax_included",
                                opening_balance = 500m,
                                range_start_balance = 500m,
                                period_business_amount = 3000m,
                                period_invoice_amount = 2000m,
                                closing_gap = 1500m,
                                unpriced_count = 2,
                                monthly = new[] { new { month = "2026-12", business_amount = 3000m, invoice_amount = 2000m, delta_amount = 1000m, cumulative_gap = 1500m, unpriced_count = 2 } }
                            }
                        }
                    }
                }));
            }
            if (path == ApiRoutes.CustomerAcceptance)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>(), summary = new { } } }));
            }
            if (path == ApiRoutes.CustomerInvoice || path == ApiRoutes.SupplierInvoice)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>(), summary = new { } } }));
            }
            if (path == ApiRoutes.CustomerPage || path == ApiRoutes.SupplierPage || path == ApiRoutes.CarrierPage || path == ApiRoutes.CustomerList || path == ApiRoutes.SupplierList)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = Array.Empty<object>() }));
        });

        using var http = new HttpClient(handler);
        var api = new WmsApiClient(http);
        var dialogs = new FakeDialogService();
        var session = CreateFullFinanceSession();
        var sessionManager = new SessionManager(api, new InMemoryConfigStore(), new InMemorySessionStore());

        using var mainVm = new MainViewModel(session, sessionManager, api, new OutboundWorkflowService(api), dialogs);

        // 验证全部 7 条 Phase 4 路由已注册且可正确实例化对应 ViewModel
        await mainVm.NavigateToRouteAsync(RoutePaths.PartnerCustomer);
        Assert.IsType<CustomerListViewModel>(mainVm.CurrentViewModel);

        await mainVm.NavigateToRouteAsync(RoutePaths.PartnerSupplier);
        Assert.IsType<SupplierListViewModel>(mainVm.CurrentViewModel);

        await mainVm.NavigateToRouteAsync(RoutePaths.PartnerCarrier);
        Assert.IsType<CarrierListViewModel>(mainVm.CurrentViewModel);

        await mainVm.NavigateToRouteWithParametersAsync(RoutePaths.FinanceAcceptance, new Dictionary<string, object?> { ["customer_id"] = "cust-77" });
        var accVm = Assert.IsType<FinanceDocumentLedgerViewModel>(mainVm.CurrentViewModel);
        Assert.Equal(FinanceDocumentKind.Acceptance, accVm.Kind);
        Assert.Equal("cust-77", accVm.FilterPartnerId);

        await mainVm.NavigateToRouteAsync(RoutePaths.FinanceInvoice);
        Assert.Equal(FinanceDocumentKind.CustomerInvoice, Assert.IsType<FinanceDocumentLedgerViewModel>(mainVm.CurrentViewModel).Kind);

        await mainVm.NavigateToRouteAsync(RoutePaths.FinanceSupplierInvoice);
        Assert.Equal(FinanceDocumentKind.SupplierInvoice, Assert.IsType<FinanceDocumentLedgerViewModel>(mainVm.CurrentViewModel).Kind);

        await mainVm.NavigateToRouteAsync(RoutePaths.FinanceInvoiceReconciliation);
        var reconVm = Assert.IsType<InvoiceReconciliationViewModel>(mainVm.CurrentViewModel);
        Assert.True(reconVm.HasUnpricedWarning);
        Assert.Single(reconVm.SelectedMonthlyRows);

        await reconVm.SwitchSideAsync(FinanceDocumentStatuses.SideCustomer);
        Assert.True(reconVm.IsCustomerSide);
        Assert.Equal(["supplier", "customer"], requestedSides);

        // 验证 HomeWorkspaceHelper 已将全部 7 条 Phase 4 模块标记为已就绪
        foreach (var path in new[]
        {
            RoutePaths.PartnerCustomer, RoutePaths.PartnerSupplier, RoutePaths.PartnerCarrier,
            RoutePaths.FinanceAcceptance, RoutePaths.FinanceInvoice, RoutePaths.FinanceSupplierInvoice,
            RoutePaths.FinanceInvoiceReconciliation
        })
        {
            var desc = HomeWorkspaceHelper.FindModule(path);
            Assert.NotNull(desc);
            Assert.True(desc!.IsImplemented, $"Module {path} should be marked implemented in Phase 4");
        }
    }
}
