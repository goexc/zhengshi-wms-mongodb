using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Modules.Finance;
using ZhengshiWMS.App.Modules.Partners;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;

namespace ZhengshiWMS.App.Services;

public interface IDialogService
{
    void ShowInfo(string title, string message);
    void ShowWarning(string title, string message);
    void ShowError(string title, string message);
    bool Confirm(string title, string message, bool warning = false);
    TaxConfirmResult ShowTaxConfirmDialog(TaxConfirmRequest request);

    IReadOnlyList<string>? PickImageFiles(string title = "选择回单图片（支持多选）");
    IReadOnlyList<string>? PickAttachmentFiles(string title = "选择凭证附件（支持多选）");
    string? PickSaveFile(string title, string defaultFileName, string filter);

    IReadOnlyList<MaterialItem>? PickMaterials(IReadOnlySet<string>? existingMaterialIds = null);
    bool ShowConfirmReceiptDialog(OutboundOrderItem order);
    void ShowDeliveryPrintPreview(DeliveryPrintDocument document);
    void ShowOrderQrCode(OutboundOrderItem order, Action? onPrintRequested = null);
    void ShowMaterialPriceHistory(MaterialItem material, string? customerId);
    void ShowAttachments(string title, IReadOnlyList<string> references, int startIndex = 0);

    bool ShowChangePasswordDialog();
    string? ShowQuickSearchDialog(IReadOnlyList<QuickSearchEntry> entries);
    void ShowAppUpdateDialog(AppVersionCheckData versionInfo);

    string? PromptText(
        string title,
        string prompt,
        string? placeholder = null,
        string confirmButtonText = "确 认",
        bool required = true,
        string requiredMessage = "内容不能为空",
        int maxLength = 200,
        string? initialValue = null,
        bool isPassword = false,
        bool trimResult = true);

    bool ShowOutboundFinanceApproveDialog(OutboundOrderItem order);
    bool ShowOutboundReviseDialog(OutboundOrderItem order);
    bool ShowOutboundCorrectDialog(OutboundOrderItem order);
    bool ShowDocumentLockDialog(
        string docLabel,
        IReadOnlyList<string> ids,
        IReadOnlyList<string> codes,
        bool isUnlock,
        Func<DocumentLockRequest, CancellationToken, Task> submitAction);
    bool ShowOutboundRemoveDialog(OutboundOrderItem order);
    void ShowReportPrintPreview(ReportPrintDocument document);

    void ShowDocumentQrCode(string titlePrefix, string code, string metaText, Action? onPrintRequested = null);
    bool ShowInboundQuickDialog(InboundReceiptItem? editingReceipt, out string createdOrUpdatedCode);
    bool ShowInboundFastDialog(out string createdCode);
    bool ShowInboundFinanceApproveDialog(InboundReceiptItem receipt);
    bool ShowInboundReviseDialog(InboundReceiptItem receipt);
    bool ShowInboundCorrectDialog(InboundReceiptItem receipt);
    bool ShowInboundRemoveDialog(InboundReceiptItem receipt);
    void ShowInboundRecordDialog(InboundReceiptItem receipt, bool canViewPrice);

    // Phase 4: 往来管理与客户财务
    Task OpenAttachmentAsync(string reference, IReadOnlyList<string>? allReferences = null);
    bool ShowPartnerEditorDialog(
        PartnerKind kind,
        CustomerItem? editingCustomer = null,
        SupplierItem? editingSupplier = null,
        CarrierItem? editingCarrier = null);
    bool ShowPartnerStatusDialog(
        string title,
        string targetName,
        string currentStatus,
        IReadOnlyList<string> availableStatuses,
        Func<string, CancellationToken, Task> submitAction);
    bool ShowPartnerReconciledDateDialog(
        string partnerKindLabel,
        string partnerName,
        long currentReconciledDateUnix,
        Func<string?, CancellationToken, Task> submitAction);
    bool ShowPartnerTransactionDialog(
        PartnerKind kind,
        string partnerId,
        string partnerName,
        decimal initialPrimaryBalance,
        decimal initialSecondaryBalance,
        bool canAddTransaction = true,
        string? initialPreset = null);
    bool ShowFinanceDocumentEditorDialog(
        FinanceDocumentKind kind,
        CustomerAcceptanceItem? editingAcceptance = null,
        CustomerInvoiceItem? editingCustomerInvoice = null,
        SupplierInvoiceItem? editingSupplierInvoice = null,
        string? defaultPartnerId = null);
    void ShowFinanceAcceptanceDetailDialog(CustomerAcceptanceItem item);
    void ShowFinanceCustomerInvoiceDetailDialog(CustomerInvoiceItem item);
    void ShowFinanceSupplierInvoiceDetailDialog(SupplierInvoiceItem item);
    bool ShowAcceptanceRedeemDialog(CustomerAcceptanceItem target);
    bool ShowInvoiceOpeningBalanceDialog(
        string side,
        InvoiceReconciliationPartner partner,
        Func<InvoiceOpeningSaveRequest, CancellationToken, Task> submitAction,
        InvoiceOpeningItem? existingOpening = null);

    // Phase 5: 物料清单、客户新料报价、计划管理与在线素材库
    bool ShowMaterialEditorDialog(MaterialItem? editingMaterial);
    bool ShowMaterialPriceManagerDialog(MaterialItem material);
    bool ShowMaterialQuoteEditorDialog(
        NewCustomerMaterialItem? delivery,
        string? existingQuoteId);
    void ShowRebuildTaskDialog(
        MaterialDeliveryRebuildTask? initialTask,
        Action<MaterialDeliveryRebuildTask?>? onTaskRefreshed = null);
    bool ShowPlanEditorDialog(PlanItem? editingPlan);
    IReadOnlyList<string>? ShowImageLibraryPickerDialog(
        string scope = "",
        bool multiSelect = false,
        int maxCount = 1);

    // Phase 6: 权限管理与系统配置（用户、角色、菜单、接口、部门、经营主体、版本管理）
    string? PickPackageFile(string title, string filter);
    bool ShowAclUserEditorDialog(AclUserItem? editingUser);
    bool ShowAclUserRolesDialog(AclUserItem user);
    bool ShowAclRoleEditorDialog(AclRoleItem? editingRole);
    bool ShowRoleMenuAssignDialog(AclRoleItem role);
    bool ShowRoleApiAssignDialog(AclRoleItem role);
    bool ShowAclMenuEditorDialog(IReadOnlyList<MenuNode> allMenus, MenuNode? editingMenu, string? defaultParentId);
    bool ShowAclApiEditorDialog(IReadOnlyList<AclApiItem> allApis, AclApiItem? editingApi, string? defaultParentId, long defaultType);
    bool ShowAclDepartmentEditorDialog(IReadOnlyList<AclDepartmentItem> allDepartments, AclDepartmentItem? editingDepartment, string? defaultParentId);
    bool ShowOperatingEntityEditorDialog(OperatingEntityItem? editingEntity);
    bool ShowAppVersionEditorDialog(AppVersionItem? editingVersion);
    void ShowAppVersionQrDialog(AppVersionItem version, string resolvedDownloadUrl);
}
