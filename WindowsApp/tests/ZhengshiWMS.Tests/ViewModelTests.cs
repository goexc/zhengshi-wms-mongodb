using System.Net.Http;
using Xunit;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Modules.Finance;
using ZhengshiWMS.App.Modules.Partners;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Tests;

internal sealed class FakeDialogService : IDialogService
{
    public bool ConfirmResult { get; set; } = true;
    public TaxConfirmResult TaxConfirmDialogResult { get; set; } = TaxConfirmResult.Ok();
    public TaxConfirmRequest? LastTaxConfirmRequest { get; private set; }
    public bool ChangePasswordResult { get; set; }
    public string? QuickSearchResult { get; set; }
    public string? PromptTextResult { get; set; }
    public string? PickSaveFileResult { get; set; }
    public bool FinanceApproveResult { get; set; }
    public bool ReviseResult { get; set; }
    public bool CorrectResult { get; set; }
    public bool LockResult { get; set; }
    public bool RemoveResult { get; set; }
    public AppVersionCheckData? ShownUpdateVersion { get; private set; }
    public ReportPrintDocument? ShownReportPrintDoc { get; private set; }
    public IReadOnlyList<MaterialItem>? PickedMaterials { get; set; }
    public List<string> ShownInfos { get; } = [];
    public List<string> ShownWarnings { get; } = [];
    public List<string> ShownErrors { get; } = [];

    public void ShowInfo(string title, string message) => ShownInfos.Add($"{title}:{message}");
    public void ShowWarning(string title, string message) => ShownWarnings.Add($"{title}:{message}");
    public void ShowError(string title, string message) => ShownErrors.Add($"{title}:{message}");
    public bool Confirm(string title, string message, bool warning = false) => ConfirmResult;
    public TaxConfirmResult ShowTaxConfirmDialog(TaxConfirmRequest request)
    {
        LastTaxConfirmRequest = request;
        return TaxConfirmDialogResult;
    }
    public IReadOnlyList<string>? PickImageFiles(string title = "") => null;
    public IReadOnlyList<string>? PickAttachmentFiles(string title = "") => null;
    public string? PickSaveFile(string title, string defaultFileName, string filter) => PickSaveFileResult;
    public IReadOnlyList<MaterialItem>? PickMaterials(IReadOnlySet<string>? existingMaterialIds = null) => PickedMaterials;
    public bool ShowConfirmReceiptDialog(OutboundOrderItem order) => false;
    public void ShowDeliveryPrintPreview(DeliveryPrintDocument document) { }
    public void ShowOrderQrCode(OutboundOrderItem order, Action? onPrintRequested = null) { }
    public void ShowMaterialPriceHistory(MaterialItem material, string? customerId) { }
    public void ShowAttachments(string title, IReadOnlyList<string> references, int startIndex = 0) { }
    public bool ShowChangePasswordDialog() => ChangePasswordResult;
    public string? ShowQuickSearchDialog(IReadOnlyList<QuickSearchEntry> entries) => QuickSearchResult;
    public void ShowAppUpdateDialog(AppVersionCheckData versionInfo) => ShownUpdateVersion = versionInfo;

    public string? LastPromptInitialValue { get; private set; }
    public bool LastPromptIsPassword { get; private set; }
    public bool LastPromptTrimResult { get; private set; } = true;
    public InvoiceOpeningItem? LastExistingOpening { get; private set; }

    public string? PromptText(
        string title,
        string prompt,
        string? placeholder = null,
        string confirmButtonText = "确 认",
        bool required = true,
        string requiredMessage = "内容不能为空",
        int maxLength = 200,
        string? initialValue = null,
        bool isPassword = false,
        bool trimResult = true)
    {
        LastPromptInitialValue = initialValue;
        LastPromptIsPassword = isPassword;
        LastPromptTrimResult = trimResult;
        return PromptTextResult;
    }
    public bool ShowOutboundFinanceApproveDialog(OutboundOrderItem order) => FinanceApproveResult;
    public bool ShowOutboundReviseDialog(OutboundOrderItem order) => ReviseResult;
    public bool ShowOutboundCorrectDialog(OutboundOrderItem order) => CorrectResult;
    public bool ShowDocumentLockDialog(string docLabel, IReadOnlyList<string> ids, IReadOnlyList<string> codes, bool isUnlock, Func<DocumentLockRequest, CancellationToken, Task> submitAction)
        => LockResult;
    public bool ShowOutboundRemoveDialog(OutboundOrderItem order) => RemoveResult;
    public void ShowReportPrintPreview(ReportPrintDocument document) => ShownReportPrintDoc = document;

    public bool InboundQuickResult { get; set; }
    public string InboundQuickCreatedCode { get; set; } = "I-2612-001";
    public bool InboundFastResult { get; set; }
    public string InboundFastCreatedCode { get; set; } = "I-2612-002";
    public bool InboundFinanceApproveResult { get; set; }
    public bool InboundReviseResult { get; set; }
    public bool InboundCorrectResult { get; set; }
    public bool InboundRemoveResult { get; set; }
    public InboundReceiptItem? ShownInboundRecordReceipt { get; private set; }
    public bool ShownInboundRecordCanViewPrice { get; private set; }
    public string? ShownDocumentQrCode { get; private set; }

    public void ShowDocumentQrCode(string titlePrefix, string code, string metaText, Action? onPrintRequested = null)
        => ShownDocumentQrCode = code;
    public bool ShowInboundQuickDialog(InboundReceiptItem? editingReceipt, out string createdOrUpdatedCode)
    {
        createdOrUpdatedCode = InboundQuickCreatedCode;
        return InboundQuickResult;
    }
    public bool ShowInboundFastDialog(out string createdCode)
    {
        createdCode = InboundFastCreatedCode;
        return InboundFastResult;
    }
    public bool ShowInboundFinanceApproveDialog(InboundReceiptItem receipt) => InboundFinanceApproveResult;
    public bool ShowInboundReviseDialog(InboundReceiptItem receipt) => InboundReviseResult;
    public bool ShowInboundCorrectDialog(InboundReceiptItem receipt) => InboundCorrectResult;
    public bool ShowInboundRemoveDialog(InboundReceiptItem receipt) => InboundRemoveResult;
    public void ShowInboundRecordDialog(InboundReceiptItem receipt, bool canViewPrice)
    {
        ShownInboundRecordReceipt = receipt;
        ShownInboundRecordCanViewPrice = canViewPrice;
    }

    // Phase 4 fake hooks
    public bool PartnerEditorResult { get; set; }
    public bool PartnerStatusResult { get; set; }
    public bool PartnerReconciledDateResult { get; set; }
    public bool PartnerTransactionResult { get; set; }
    public bool FinanceEditorResult { get; set; }
    public bool AcceptanceRedeemResult { get; set; }
    public bool InvoiceOpeningResult { get; set; }
    public List<string> OpenedAttachments { get; } = [];
    public CustomerAcceptanceItem? ShownAcceptanceDetail { get; private set; }
    public CustomerInvoiceItem? ShownCustomerInvoiceDetail { get; private set; }
    public SupplierInvoiceItem? ShownSupplierInvoiceDetail { get; private set; }

    public Task OpenAttachmentAsync(string reference, IReadOnlyList<string>? allReferences = null)
    {
        OpenedAttachments.Add(reference);
        return Task.CompletedTask;
    }

    public bool ShowPartnerEditorDialog(PartnerKind kind, CustomerItem? editingCustomer = null, SupplierItem? editingSupplier = null, CarrierItem? editingCarrier = null)
        => PartnerEditorResult;

    public bool ShowPartnerStatusDialog(string title, string targetName, string currentStatus, IReadOnlyList<string> availableStatuses, Func<string, CancellationToken, Task> submitAction)
        => PartnerStatusResult;

    public bool ShowPartnerReconciledDateDialog(string partnerKindLabel, string partnerName, long currentReconciledDateUnix, Func<string?, CancellationToken, Task> submitAction)
        => PartnerReconciledDateResult;

    public bool ShowPartnerTransactionDialog(PartnerKind kind, string partnerId, string partnerName, decimal initialPrimaryBalance, decimal initialSecondaryBalance, bool canAddTransaction = true, string? initialPreset = null)
        => PartnerTransactionResult;

    public bool ShowFinanceDocumentEditorDialog(FinanceDocumentKind kind, CustomerAcceptanceItem? editingAcceptance = null, CustomerInvoiceItem? editingCustomerInvoice = null, SupplierInvoiceItem? editingSupplierInvoice = null, string? defaultPartnerId = null)
        => FinanceEditorResult;

    public void ShowFinanceAcceptanceDetailDialog(CustomerAcceptanceItem item) => ShownAcceptanceDetail = item;
    public void ShowFinanceCustomerInvoiceDetailDialog(CustomerInvoiceItem item) => ShownCustomerInvoiceDetail = item;
    public void ShowFinanceSupplierInvoiceDetailDialog(SupplierInvoiceItem item) => ShownSupplierInvoiceDetail = item;
    public bool ShowAcceptanceRedeemDialog(CustomerAcceptanceItem target) => AcceptanceRedeemResult;
    public bool ShowInvoiceOpeningBalanceDialog(string side, InvoiceReconciliationPartner partner, Func<InvoiceOpeningSaveRequest, CancellationToken, Task> submitAction, InvoiceOpeningItem? existingOpening = null)
    {
        LastExistingOpening = existingOpening;
        return InvoiceOpeningResult;
    }

    // Phase 5 fake hooks
    public bool MaterialEditorResult { get; set; }
    public bool MaterialPriceManagerResult { get; set; }
    public bool MaterialQuoteEditorResult { get; set; }
    public bool PlanEditorResult { get; set; }
    public IReadOnlyList<string>? PickedLibraryImages { get; set; }
    public MaterialDeliveryRebuildTask? ShownRebuildTask { get; private set; }

    public bool ShowMaterialEditorDialog(MaterialItem? editingMaterial)
        => MaterialEditorResult;

    public bool ShowMaterialPriceManagerDialog(MaterialItem material)
        => MaterialPriceManagerResult;

    public bool ShowMaterialQuoteEditorDialog(NewCustomerMaterialItem? delivery, string? existingQuoteId)
        => MaterialQuoteEditorResult;

    public void ShowRebuildTaskDialog(MaterialDeliveryRebuildTask? initialTask, Action<MaterialDeliveryRebuildTask?>? onTaskRefreshed = null)
        => ShownRebuildTask = initialTask;

    public bool ShowPlanEditorDialog(PlanItem? editingPlan)
        => PlanEditorResult;

    public IReadOnlyList<string>? ShowImageLibraryPickerDialog(string scope = "", bool multiSelect = false, int maxCount = 1)
        => PickedLibraryImages;

    // Phase 6 fake hooks
    public string? PickedPackageFilePath { get; set; }
    public bool AclEditorResult { get; set; }
    public string? ShownAppVersionQrUrl { get; private set; }

    public string? PickPackageFile(string title, string filter) => PickedPackageFilePath;
    public bool ShowAclUserEditorDialog(AclUserItem? editingUser) => AclEditorResult;
    public bool ShowAclUserRolesDialog(AclUserItem user) => AclEditorResult;
    public bool ShowAclRoleEditorDialog(AclRoleItem? editingRole) => AclEditorResult;
    public bool ShowRoleMenuAssignDialog(AclRoleItem role) => AclEditorResult;
    public bool ShowRoleApiAssignDialog(AclRoleItem role) => AclEditorResult;
    public bool ShowAclMenuEditorDialog(IReadOnlyList<MenuNode> allMenus, MenuNode? editingMenu, string? defaultParentId) => AclEditorResult;
    public bool ShowAclApiEditorDialog(IReadOnlyList<AclApiItem> allApis, AclApiItem? editingApi, string? defaultParentId, long defaultType) => AclEditorResult;
    public bool ShowAclDepartmentEditorDialog(IReadOnlyList<AclDepartmentItem> allDepartments, AclDepartmentItem? editingDepartment, string? defaultParentId) => AclEditorResult;
    public bool ShowOperatingEntityEditorDialog(OperatingEntityItem? editingEntity) => AclEditorResult;
    public bool ShowAppVersionEditorDialog(AppVersionItem? editingVersion) => AclEditorResult;
    public void ShowAppVersionQrDialog(AppVersionItem version, string resolvedDownloadUrl) => ShownAppVersionQrUrl = resolvedDownloadUrl;
}

public sealed class ViewModelTests
{
    [Fact]
    public async Task FastReceiptViewModelCalculatesExactDecimalTotalsAndLocksOnUncertainFailure()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.CustomerList)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[]
                        {
                            new { id = "65f000000000000000000001", name = "华泰钢构", code = "C001", default_tax_mode = "tax_excluded" }
                        }
                    }
                }));
            }
            if (req.RequestUri!.AbsolutePath == ApiRoutes.OutboundCustomerMaterials)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { material_id = "65f100000000000000000001", name = "螺栓", model = "M10", specification = "304", unit = "个", delivery_count = 5 }
                    }
                }));
            }
            if (req.RequestUri!.AbsolutePath == ApiRoutes.MaterialLatestPrices)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { material_id = "65f100000000000000000001", price = 0.35m, has_price = true, source_type = "outbound" }
                    }
                }));
            }
            throw new HttpRequestException("simulated timeout");
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var workflow = new OutboundWorkflowService(apiClient);
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var vm = new FastReceiptViewModel(apiClient, workflow, dialogs, _ => { }, (_, _) => { });

        await vm.EnsureCustomersLoadedAsync();
        Assert.Single(vm.FilteredCustomers);

        vm.SelectedCustomer = vm.FilteredCustomers[0];
        Assert.False(vm.HeaderTaxIncluded); // 自动带出客户默认未税

        vm.OrderCode = "O-202612-999";
        vm.AddFrequentMaterialCommand.Execute(new OutboundCustomerMaterialItem
        {
            MaterialId = "65f100000000000000000001",
            Name = "螺栓",
            Model = "M10",
            Specification = "304",
            Unit = "个"
        });
        await vm.RefreshBatchReferencePricesCommand.ExecuteAsync(null);

        Assert.Single(vm.Lines);
        Assert.Null(vm.Lines[0].Quantity);
        Assert.Equal(string.Empty, vm.Lines[0].QuantityText);
        // 不预先填入单价：保持为空，参考价仅作提示，由用户自行选择或点击带入
        Assert.Equal(0m, vm.Lines[0].Price);
        Assert.Equal(string.Empty, vm.Lines[0].PriceText);
        Assert.Equal(0.35m, vm.Lines[0].ReferencePrice);
        Assert.Equal("历史价 ¥0.35", vm.Lines[0].ReferenceHint);
        Assert.Equal(0m, vm.TotalAmount);

        // 用户主动选用参考价后填入输入框
        vm.ApplyAllReferencePricesCommand.Execute(null);
        Assert.Equal(0.35m, vm.Lines[0].Price);
        Assert.Equal("0.35", vm.Lines[0].PriceText);

        // 数量为空时不能提交，必须拦截并提醒
        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Single(dialogs.ShownWarnings);
        Assert.False(vm.IsLocked);

        vm.Lines[0].Quantity = 100m;
        Assert.Equal("100", vm.Lines[0].QuantityText);
        Assert.Equal(35.00m, vm.TotalAmount);
        Assert.Equal(0m, vm.TaxableAmount); // 未税不计入开票池

        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.True(vm.IsLocked); // 网络不确定自动防重锁定
        Assert.False(vm.CanEditForm);
    }

    [Fact]
    public async Task FastDispatchThreeStepFlowAndQuantityStepperWorkSmoothly()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.CustomerList)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new
                    {
                        total = 1,
                        list = new[] { new { id = "65f000000000000000000001", name = "双喜机械", code = "C01" } }
                    }
                }));
            }
            if (req.RequestUri!.AbsolutePath == ApiRoutes.OutboundCustomerMaterials)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { material_id = "65f100000000000000000001", name = "六角螺栓", model = "M12×40", specification = "304", unit = "个", delivery_count = 12 }
                    }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok", data = new { total = 0, list = Array.Empty<object>() } }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var session = new UserSession
        {
            ApiBaseUrl = ClientConstants.DefaultApiBaseUrl,
            Login = new LoginData { Name = "王师傅" },
            Profile = new UserProfile { Name = "王师傅", CompanyName = "双喜" },
            Permissions = new AccountPermissions()
        };
        var dialogs = new FakeDialogService();
        var vm = new FastDispatchViewModel(apiClient, session, dialogs, _ => { }, () => { }, (_, _) => { });

        // 未选客户不能进第 2 步，且必须弹窗提醒中老年用户
        Assert.Equal(0, vm.CurrentStep);
        vm.NextFromStep0Command.Execute(null);
        Assert.Equal(0, vm.CurrentStep);
        Assert.True(vm.HasError);
        Assert.Single(dialogs.ShownWarnings);

        await vm.EnsureCustomersLoadedAsync();
        vm.SelectedCustomer = vm.FilteredCustomers[0];
        Assert.False(vm.HasError); // 修正后自动消除红横幅
        vm.NextFromStep0Command.Execute(null);
        Assert.Equal(1, vm.CurrentStep);

        // 未选货不能进第 3 步，且必须弹窗提醒
        vm.NextFromStep1Command.Execute(null);
        Assert.Equal(1, vm.CurrentStep);
        Assert.Equal(2, dialogs.ShownWarnings.Count);

        // 点选常购物料进入第 3 步：新行数量默认为空，直接输入与步进器均正常工作
        var opt = new FrequentMaterialOptionVm(
            new OutboundCustomerMaterialItem { MaterialId = "65f100000000000000000001", Name = "六角螺栓", Model = "M12×40", Unit = "个" },
            false);
        vm.ToggleFrequentMaterialCommand.Execute(opt);
        Assert.Single(vm.Lines);
        Assert.Null(vm.Lines[0].Quantity);
        Assert.Equal(string.Empty, vm.Lines[0].QuantityText);

        vm.NextFromStep1Command.Execute(null);
        Assert.Equal(2, vm.CurrentStep);

        // 空值状态下点击减号保持为空，点击保存会被校验拦下
        vm.DecrementQuantityCommand.Execute(vm.Lines[0]);
        Assert.Null(vm.Lines[0].Quantity);
        Assert.Equal(string.Empty, vm.Lines[0].QuantityText);

        await vm.SaveOnlyCommand.ExecuteAsync(null);
        Assert.Equal(3, dialogs.ShownWarnings.Count);

        // 空值状态下点击加号从 1 起步，继续加减正常运行
        vm.IncrementQuantityCommand.Execute(vm.Lines[0]);
        Assert.Equal(1m, vm.Lines[0].Quantity);
        Assert.Equal("1", vm.Lines[0].QuantityText);
        vm.IncrementQuantityCommand.Execute(vm.Lines[0]);
        Assert.Equal(2m, vm.Lines[0].Quantity);
        vm.DecrementQuantityCommand.Execute(vm.Lines[0]);
        Assert.Equal(1m, vm.Lines[0].Quantity);
        vm.DecrementQuantityCommand.Execute(vm.Lines[0]); // 不低于 1
        Assert.Equal(1m, vm.Lines[0].Quantity);

        // 支持直接输入小数并清空恢复空态
        vm.Lines[0].QuantityText = "12.5";
        Assert.Equal(12.5m, vm.Lines[0].Quantity);
        vm.Lines[0].QuantityText = string.Empty;
        Assert.Null(vm.Lines[0].Quantity);
    }

    [Fact]
    public async Task ConfirmReceiptOnSiteMaterialStartsEmptyAndValidatesBeforeSubmit()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == ApiRoutes.OutboundMaterials)
            {
                return Task.FromResult(StubHttpMessageHandler.JsonResponse(new
                {
                    code = 200,
                    msg = "ok",
                    data = new[]
                    {
                        new { material_id = "m-1", name = "螺栓", model = "M8", specification = "", unit = "个", quantity = 10m }
                    }
                }));
            }
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(new { code = 200, msg = "ok" }));
        });

        using var http = new HttpClient(handler);
        var apiClient = new WmsApiClient(http);
        var dialogs = new FakeDialogService
        {
            PickedMaterials =
            [
                new MaterialItem { Id = "m-2", Name = "垫片", Model = "D8", Unit = "个" }
            ]
        };
        var vm = new ConfirmReceiptViewModel(apiClient, dialogs, new OutboundOrderItem { Code = "O-1", CustomerName = "测试客户" });

        await vm.InitializeAsync();
        Assert.Single(vm.Lines);
        Assert.Equal(10m, vm.Lines[0].ActualQuantity);
        Assert.Equal("10", vm.Lines[0].ActualQuantityText);

        vm.AddMaterialOnSiteCommand.Execute(null);
        Assert.Equal(2, vm.Lines.Count);
        Assert.Null(vm.Lines[1].ActualQuantity);
        Assert.Equal(string.Empty, vm.Lines[1].ActualQuantityText);

        await vm.SubmitCommand.ExecuteAsync(null);
        Assert.Single(dialogs.ShownWarnings);
    }
}
