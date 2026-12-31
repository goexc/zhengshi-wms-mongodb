using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Linux.App.Modules.Acl;
using ZhengshiWMS.Linux.App.Modules.Partners;
using ZhengshiWMS.Linux.App.Navigation;

namespace ZhengshiWMS.Linux.App.Services;

public sealed record LinuxTaxConfirmRequest(
    string PartnerKindLabel,
    string PartnerName,
    string PartnerDefaultTaxMode,
    string HeaderTaxMode,
    int IncludedLineCount,
    int ExcludedLineCount,
    decimal IncludedAmount,
    decimal ExcludedAmount,
    bool CanSavePartnerDefault,
    string? ExtraWarning = null,
    string ConfirmButtonText = "确认提交");

public sealed record LinuxTaxConfirmResult(bool Confirmed, string? SavePartnerDefaultMode = null);

/// <summary>
/// Avalonia 异步弹窗与原生文件选择器服务契约（全程 async，绝不阻塞 UI 线程，兼容 Wayland/XWayland）。
/// </summary>
public interface ILinuxDialogService
{
    Task ShowInfoAsync(string title, string message);
    Task ShowWarningAsync(string title, string message);
    Task ShowErrorAsync(string title, string message);
    Task<bool> ConfirmAsync(string title, string message, bool warning = false);
    Task<LinuxTaxConfirmResult> ShowTaxConfirmAsync(LinuxTaxConfirmRequest request);

    Task<IReadOnlyList<string>?> PickImageFilesAsync(string title = "选择回单图片（支持多选）");
    Task<string?> PickFileAsync(string title, IReadOnlyList<string> patterns, string fileTypeLabel);
    Task<string?> PickSaveFileAsync(string title, string defaultFileName, string extension, string fileTypeLabel);

    Task<IReadOnlyList<MaterialItem>?> PickMaterialsAsync(IReadOnlySet<string>? existingMaterialIds = null);
    Task<bool> ShowConfirmReceiptDialogAsync(OutboundOrderItem order);
    Task ShowDeliveryPrintPreviewAsync(DeliveryPrintDocument document);
    Task ShowOrderQrCodeAsync(OutboundOrderItem order, Func<Task>? onPrintRequested = null);
    Task ShowAttachmentsAsync(string title, IReadOnlyList<string> references, int startIndex = 0);
    Task<bool> ShowChangePasswordDialogAsync();
    Task<string?> ShowQuickSearchDialogAsync(IReadOnlyList<QuickSearchEntry> entries);
    Task ShowPhase0DiagnosticsAsync();

    // Phase 2: 出库财务闭环与报表打印
    Task<string?> PromptTextAsync(
        string title,
        string prompt,
        string? placeholder = null,
        string confirmButtonText = "确 认",
        bool required = true,
        string requiredMessage = "内容不能为空",
        int maxLength = 300,
        string? initialValue = null);

    Task<bool> ShowOutboundFinanceApproveDialogAsync(OutboundOrderItem order, bool canEditCustomer = false);
    Task<bool> ShowOutboundReviseDialogAsync(OutboundOrderItem order);
    Task<bool> ShowOutboundCorrectDialogAsync(OutboundOrderItem order, bool canEditCustomer = false);
    Task<bool> ShowDocumentLockDialogAsync(
        string docLabel,
        IReadOnlyList<string> ids,
        IReadOnlyList<string> codes,
        bool isUnlock,
        Func<DocumentLockRequest, CancellationToken, Task> submitAction);
    Task<bool> ShowOutboundRemoveDialogAsync(OutboundOrderItem order);
    Task ShowReportPrintPreviewAsync(ReportPrintDocument document);

    // Phase 3: 入库全生命周期闭环
    Task<bool> ShowInboundQuickDialogAsync(InboundReceiptItem? editingReceipt = null);
    Task<bool> ShowInboundFastDialogAsync(bool canEditSupplier = false, bool canEditCustomer = false);
    Task<bool> ShowInboundFinanceApproveDialogAsync(InboundReceiptItem receipt, bool canEditSupplier = false, bool canEditCustomer = false);
    Task<bool> ShowInboundReviseDialogAsync(InboundReceiptItem receipt);
    Task<bool> ShowInboundCorrectDialogAsync(InboundReceiptItem receipt);
    Task ShowInboundRecordDialogAsync(InboundReceiptItem receipt, bool canViewPrice);
    Task<bool> ShowInboundRemoveDialogAsync(InboundReceiptItem receipt);

    // Phase 4: 往来单位与财务票据/差额对账
    Task<bool> ShowCustomerEditDialogAsync(CustomerItem? editing = null);
    Task<bool> ShowSupplierEditDialogAsync(SupplierItem? editing = null);
    Task<bool> ShowCarrierEditDialogAsync(CarrierItem? editing = null);
    Task<bool> ShowPartnerLedgerDialogAsync(PartnerLedgerTarget target);
    Task<bool> ShowAcceptanceEditDialogAsync(CustomerAcceptanceItem? editing = null);
    Task<bool> ShowAcceptanceRedeemDialogAsync(CustomerAcceptanceItem item);
    Task<bool> ShowCustomerInvoiceEditDialogAsync(CustomerInvoiceItem? editing = null);
    Task<bool> ShowSupplierInvoiceEditDialogAsync(SupplierInvoiceItem? editing = null);
    Task<bool> ShowInvoiceOpeningDialogAsync(string side, InvoiceReconciliationPartner partner);

    // Phase 5: 物料、报价、计划与系统权限配置
    Task<bool> ShowMaterialEditDialogAsync(MaterialItem? editing = null);
    Task ShowMaterialPricesDialogAsync(MaterialItem material, bool canEdit);
    Task<bool> ShowMaterialQuoteEditDialogAsync(NewCustomerMaterialItem? delivery, MaterialQuoteItem? existing);
    Task<bool> ShowPlanEditDialogAsync(PlanItem? editing = null);
    Task<bool> ShowAclCheckListDialogAsync(string title, string subtitle, IEnumerable<AclCheckOptionVm> options, Func<IReadOnlyList<string>, Task> saveAction);
    Task<bool> ShowAclUserEditDialogAsync(AclUserItem? editing = null);
    Task<bool> ShowAclNodeEditDialogAsync(AclTreeKind kind, string parentId, MenuNode? menu, AclApiItem? api, AclDepartmentItem? dept);
    Task<bool> ShowOperatingEntityEditDialogAsync(OperatingEntityItem? editing = null);
    Task<bool> ShowAppVersionEditDialogAsync(AppVersionItem? editing = null);
}
