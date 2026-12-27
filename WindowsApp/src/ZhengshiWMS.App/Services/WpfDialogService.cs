using Microsoft.Win32;
using System.Windows;
using ZhengshiWMS.App.Modules.Acl;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Modules.Finance;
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
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Services;

public sealed class WpfDialogService : IDialogService
{
    private readonly IWmsApiClient _apiClient;
    private readonly SessionManager _sessionManager;
    private readonly IAppUpdateService _updateService;
    private readonly IAttachmentFileService _attachmentFileService;
    private readonly IClipboardService? _clipboardService;

    public WpfDialogService(
        IWmsApiClient apiClient,
        SessionManager sessionManager,
        IAppUpdateService updateService,
        IAttachmentFileService attachmentFileService,
        IClipboardService? clipboardService = null)
    {
        _apiClient = apiClient;
        _sessionManager = sessionManager;
        _updateService = updateService;
        _attachmentFileService = attachmentFileService;
        _clipboardService = clipboardService;
    }

    private static Window? ActiveOwner()
    {
        var app = Application.Current;
        if (app is null) return null;
        var active = app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible && w.IsLoaded);
        if (active is not null) return active;
        return app.MainWindow is { IsVisible: true, IsLoaded: true } mw ? mw : null;
    }

    public void ShowInfo(string title, string message)
    {
        var owner = ActiveOwner();
        if (owner is not null)
            MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        else
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public void ShowWarning(string title, string message)
    {
        var owner = ActiveOwner();
        if (owner is not null)
            MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        else
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public void ShowError(string title, string message)
    {
        var owner = ActiveOwner();
        if (owner is not null)
            MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        else
            MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
    }

    public bool Confirm(string title, string message, bool warning = false)
    {
        var icon = warning ? MessageBoxImage.Warning : MessageBoxImage.Question;
        var owner = ActiveOwner();
        var result = owner is not null
            ? MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, icon)
            : MessageBox.Show(message, title, MessageBoxButton.YesNo, icon);
        return result == MessageBoxResult.Yes;
    }

    public IReadOnlyList<string>? PickImageFiles(string title = "选择回单图片（支持多选）")
    {
        var dlg = new OpenFileDialog
        {
            Title = title,
            Multiselect = true,
            Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|所有文件 (*.*)|*.*"
        };
        return dlg.ShowDialog(ActiveOwner()) == true ? dlg.FileNames : null;
    }

    public IReadOnlyList<string>? PickAttachmentFiles(string title = "选择凭证附件（支持多选）")
    {
        var dlg = new OpenFileDialog
        {
            Title = title,
            Multiselect = true,
            Filter = "凭证文件 (*.png;*.jpg;*.jpeg;*.webp;*.pdf;*.ofd;*.doc;*.docx;*.xls;*.xlsx)|*.png;*.jpg;*.jpeg;*.webp;*.pdf;*.ofd;*.doc;*.docx;*.xls;*.xlsx|图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|所有文件 (*.*)|*.*"
        };
        return dlg.ShowDialog(ActiveOwner()) == true ? dlg.FileNames : null;
    }

    public string? PickSaveFile(string title, string defaultFileName, string filter)
    {
        var dlg = new SaveFileDialog
        {
            Title = title,
            FileName = defaultFileName,
            Filter = filter
        };
        return dlg.ShowDialog(ActiveOwner()) == true ? dlg.FileName : null;
    }

    public IReadOnlyList<MaterialItem>? PickMaterials(IReadOnlySet<string>? existingMaterialIds = null)
    {
        var vm = new MaterialPickerViewModel(_apiClient, existingMaterialIds);
        var win = new MaterialPickerWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true ? vm.GetConfirmedSelections() : null;
    }

    public bool ShowConfirmReceiptDialog(OutboundOrderItem order)
    {
        var vm = new ConfirmReceiptViewModel(_apiClient, this, order);
        var win = new ConfirmReceiptWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public void ShowDeliveryPrintPreview(DeliveryPrintDocument document)
    {
        var vm = new DeliveryPrintPreviewViewModel(_sessionManager, this, document);
        var win = new DeliveryPrintPreviewWindow(vm) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public void ShowOrderQrCode(OutboundOrderItem order, Action? onPrintRequested = null)
    {
        var win = new OrderQrCodeWindow(order, onPrintRequested) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public void ShowMaterialPriceHistory(MaterialItem material, string? customerId)
    {
        var win = new MaterialPriceHistoryWindow(_apiClient, material, customerId) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public void ShowAttachments(string title, IReadOnlyList<string> references, int startIndex = 0)
    {
        var win = new AttachmentViewerWindow(_apiClient, title, references, startIndex) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public bool ShowChangePasswordDialog()
    {
        var win = new ChangePasswordWindow(_apiClient) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public string? ShowQuickSearchDialog(IReadOnlyList<QuickSearchEntry> entries)
    {
        var win = new QuickSearchWindow(entries) { Owner = ActiveOwner() };
        return win.ShowDialog() == true ? win.SelectedRoutePath : null;
    }

    public void ShowAppUpdateDialog(AppVersionCheckData versionInfo)
    {
        var win = new AppUpdateWindow(_updateService, versionInfo) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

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
        var win = new PromptTextWindow(title, prompt, placeholder, confirmButtonText, required, requiredMessage, maxLength, initialValue, isPassword, trimResult)
        {
            Owner = ActiveOwner()
        };
        return win.ShowDialog() == true ? win.ResultText : null;
    }

    public bool ShowOutboundFinanceApproveDialog(OutboundOrderItem order)
    {
        var vm = new OutboundFinanceApproveViewModel(_apiClient, this, order, canEditCustomer: CanEditPartner(isCustomer: true));
        var win = new OutboundFinanceApproveWindow(_apiClient, vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public TaxConfirmResult ShowTaxConfirmDialog(TaxConfirmRequest request)
    {
        var win = new TaxConfirmDialogWindow(request) { Owner = ActiveOwner() };
        return win.ShowDialog() == true ? win.Result : TaxConfirmResult.Cancel;
    }

    private bool CanEditPartner(bool isCustomer)
    {
        var buttons = _sessionManager.CurrentSession?.Permissions.Buttons;
        if (buttons is null) return false;
        return isCustomer
            ? PermissionChecker.CanEditCustomer(buttons)
            : PermissionChecker.CanEditSupplier(buttons);
    }

    public bool ShowOutboundReviseDialog(OutboundOrderItem order)
    {
        var vm = new OutboundReviseViewModel(_apiClient, this, order);
        var win = new OutboundReviseWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowOutboundCorrectDialog(OutboundOrderItem order)
    {
        var vm = new OutboundCorrectViewModel(_apiClient, this, order, canEditCustomer: CanEditPartner(isCustomer: true));
        var win = new OutboundCorrectWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowDocumentLockDialog(
        string docLabel,
        IReadOnlyList<string> ids,
        IReadOnlyList<string> codes,
        bool isUnlock,
        Func<DocumentLockRequest, CancellationToken, Task> submitAction)
    {
        var win = new DocumentLockWindow(docLabel, ids, codes, isUnlock, submitAction) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowOutboundRemoveDialog(OutboundOrderItem order)
    {
        var vm = new OutboundRemoveViewModel(_apiClient, order.Id, order.Code);
        var win = new OutboundRemoveWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public void ShowReportPrintPreview(ReportPrintDocument document)
    {
        var vm = new ReportPrintPreviewViewModel(_sessionManager, this, document);
        var win = new ReportPrintPreviewWindow(vm) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public void ShowDocumentQrCode(string titlePrefix, string code, string metaText, Action? onPrintRequested = null)
    {
        var win = new OrderQrCodeWindow(titlePrefix, code, metaText, onPrintRequested) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public bool ShowInboundQuickDialog(InboundReceiptItem? editingReceipt, out string createdOrUpdatedCode)
    {
        var vm = new InboundQuickViewModel(_apiClient, this, editingReceipt);
        var win = new InboundQuickWindow(vm) { Owner = ActiveOwner() };
        var ok = win.ShowDialog() == true;
        createdOrUpdatedCode = win.CreatedCode;
        return ok;
    }

    public bool ShowInboundFastDialog(out string createdCode)
    {
        var vm = new InboundFastViewModel(
            _apiClient,
            this,
            canEditSupplier: CanEditPartner(isCustomer: false),
            canEditCustomer: CanEditPartner(isCustomer: true));
        var win = new InboundFastWindow(vm) { Owner = ActiveOwner() };
        var ok = win.ShowDialog() == true;
        createdCode = win.CreatedCode;
        return ok;
    }

    public bool ShowInboundFinanceApproveDialog(InboundReceiptItem receipt)
    {
        var vm = new InboundFinanceApproveViewModel(
            _apiClient,
            this,
            receipt,
            canEditSupplier: CanEditPartner(isCustomer: false),
            canEditCustomer: CanEditPartner(isCustomer: true));
        var win = new InboundFinanceApproveWindow(_apiClient, vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowInboundReviseDialog(InboundReceiptItem receipt)
    {
        var vm = new InboundReviseViewModel(_apiClient, receipt);
        var win = new InboundReviseWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowInboundCorrectDialog(InboundReceiptItem receipt)
    {
        var vm = new InboundCorrectViewModel(
            _apiClient,
            this,
            receipt,
            canEditSupplier: CanEditPartner(isCustomer: false),
            canEditCustomer: CanEditPartner(isCustomer: true));
        var win = new InboundCorrectWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowInboundRemoveDialog(InboundReceiptItem receipt)
    {
        var vm = new InboundRemoveViewModel(_apiClient, receipt.Id, receipt.Code);
        var win = new InboundRemoveWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public void ShowInboundRecordDialog(InboundReceiptItem receipt, bool canViewPrice)
    {
        var vm = new InboundRecordViewModel(_apiClient, receipt, canViewPrice);
        var win = new InboundRecordWindow(vm) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public async Task OpenAttachmentAsync(string reference, IReadOnlyList<string>? allReferences = null)
    {
        if (string.IsNullOrWhiteSpace(reference)) return;

        if (_attachmentFileService.IsImageReference(reference))
        {
            var imageList = (allReferences ?? [reference])
                .Where(r => !string.IsNullOrWhiteSpace(r) && _attachmentFileService.IsImageReference(r))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (imageList.Count == 0) imageList.Add(reference);
            // 将当前点击图片前置
            if (imageList.Remove(reference)) imageList.Insert(0, reference);
            ShowAttachments("凭证图片预览", imageList);
            return;
        }

        try
        {
            var localPath = await _attachmentFileService.DownloadToPreviewCacheAsync(reference);
            _attachmentFileService.OpenWithDefaultApp(localPath);
        }
        catch (Exception ex)
        {
            ShowError("打开附件失败", ApiErrorFormatter.Format(ex));
        }
    }

    public bool ShowPartnerEditorDialog(
        PartnerKind kind,
        CustomerItem? editingCustomer = null,
        SupplierItem? editingSupplier = null,
        CarrierItem? editingCarrier = null)
    {
        var vm = new PartnerEditorViewModel(_apiClient, this, kind, editingCustomer, editingSupplier, editingCarrier);
        var win = new PartnerEditorWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowPartnerStatusDialog(
        string title,
        string targetName,
        string currentStatus,
        IReadOnlyList<string> availableStatuses,
        Func<string, CancellationToken, Task> submitAction)
    {
        var win = new PartnerStatusWindow(title, targetName, currentStatus, availableStatuses, submitAction) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowPartnerReconciledDateDialog(
        string partnerKindLabel,
        string partnerName,
        long currentReconciledDateUnix,
        Func<string?, CancellationToken, Task> submitAction)
    {
        var win = new PartnerReconciledDateWindow(partnerKindLabel, partnerName, currentReconciledDateUnix, submitAction) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowPartnerTransactionDialog(
        PartnerKind kind,
        string partnerId,
        string partnerName,
        decimal initialPrimaryBalance,
        decimal initialSecondaryBalance,
        bool canAddTransaction = true,
        string? initialPreset = null)
    {
        var vm = new PartnerTransactionViewModel(
            _apiClient,
            this,
            kind,
            partnerId,
            partnerName,
            initialPrimaryBalance,
            initialSecondaryBalance,
            canAddTransaction,
            initialPreset);
        var win = new PartnerTransactionWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowFinanceDocumentEditorDialog(
        FinanceDocumentKind kind,
        CustomerAcceptanceItem? editingAcceptance = null,
        CustomerInvoiceItem? editingCustomerInvoice = null,
        SupplierInvoiceItem? editingSupplierInvoice = null,
        string? defaultPartnerId = null)
    {
        var vm = new FinanceDocumentEditorViewModel(
            _apiClient,
            this,
            kind,
            editingAcceptance,
            editingCustomerInvoice,
            editingSupplierInvoice,
            defaultPartnerId);
        var win = new FinanceDocumentEditorWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public void ShowFinanceAcceptanceDetailDialog(CustomerAcceptanceItem item)
    {
        var win = new FinanceDocumentDetailWindow(this, item) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public void ShowFinanceCustomerInvoiceDetailDialog(CustomerInvoiceItem item)
    {
        var win = new FinanceDocumentDetailWindow(this, item) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public void ShowFinanceSupplierInvoiceDetailDialog(SupplierInvoiceItem item)
    {
        var win = new FinanceDocumentDetailWindow(this, item) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public bool ShowAcceptanceRedeemDialog(CustomerAcceptanceItem target)
    {
        var vm = new AcceptanceRedeemViewModel(_apiClient, this, target);
        var win = new AcceptanceRedeemWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowInvoiceOpeningBalanceDialog(
        string side,
        InvoiceReconciliationPartner partner,
        Func<InvoiceOpeningSaveRequest, CancellationToken, Task> submitAction,
        InvoiceOpeningItem? existingOpening = null)
    {
        var win = new InvoiceOpeningBalanceWindow(side, partner, submitAction, existingOpening) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowMaterialEditorDialog(MaterialItem? editingMaterial)
    {
        var vm = new MaterialEditorViewModel(_apiClient, this, editingMaterial);
        var win = new MaterialEditorWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowMaterialPriceManagerDialog(MaterialItem material)
    {
        var win = new MaterialPriceHistoryWindow(_apiClient, material, customerId: null, allowDelete: true)
        {
            Owner = ActiveOwner()
        };
        win.ShowDialog();
        return win.HasChanges;
    }

    public bool ShowMaterialQuoteEditorDialog(
        NewCustomerMaterialItem? delivery,
        string? existingQuoteId)
    {
        var vm = new MaterialQuoteEditorViewModel(_apiClient, this, delivery, existingQuoteId);
        var win = new MaterialQuoteEditorWindow(vm) { Owner = ActiveOwner() };
        win.ShowDialog();
        return vm.HasChanges;
    }

    public void ShowRebuildTaskDialog(
        MaterialDeliveryRebuildTask? initialTask,
        Action<MaterialDeliveryRebuildTask?>? onTaskRefreshed = null)
    {
        var win = new RebuildTaskWindow(_apiClient, initialTask, onTaskRefreshed) { Owner = ActiveOwner() };
        win.ShowDialog();
    }

    public bool ShowPlanEditorDialog(PlanItem? editingPlan)
    {
        var vm = new PlanEditorViewModel(_apiClient, this, editingPlan);
        var win = new PlanEditorWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public IReadOnlyList<string>? ShowImageLibraryPickerDialog(
        string scope = "",
        bool multiSelect = false,
        int maxCount = 1)
    {
        var vm = new ImageLibraryPickerViewModel(_apiClient, this, scope, multiSelect, maxCount);
        var win = new ImageLibraryPickerWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true ? vm.GetSelectedKeys() : null;
    }

    public string? PickPackageFile(string title, string filter)
    {
        var dlg = new OpenFileDialog
        {
            Title = title,
            Multiselect = false,
            Filter = filter
        };
        return dlg.ShowDialog(ActiveOwner()) == true ? dlg.FileName : null;
    }

    public bool ShowAclUserEditorDialog(AclUserItem? editingUser)
    {
        var win = new AclUserEditorWindow(_apiClient, editingUser) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowAclUserRolesDialog(AclUserItem user)
    {
        var win = new AclUserRolesWindow(_apiClient, user) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowAclRoleEditorDialog(AclRoleItem? editingRole)
    {
        var win = new AclRoleEditorWindow(_apiClient, editingRole) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowRoleMenuAssignDialog(AclRoleItem role)
    {
        var win = new RolePermissionTreeWindow(_apiClient, role, RolePermissionTreeKind.Menus) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowRoleApiAssignDialog(AclRoleItem role)
    {
        var win = new RolePermissionTreeWindow(_apiClient, role, RolePermissionTreeKind.Apis) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowAclMenuEditorDialog(IReadOnlyList<MenuNode> allMenus, MenuNode? editingMenu, string? defaultParentId)
    {
        var win = new AclMenuEditorWindow(_apiClient, allMenus, editingMenu, defaultParentId) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowAclApiEditorDialog(IReadOnlyList<AclApiItem> allApis, AclApiItem? editingApi, string? defaultParentId, long defaultType)
    {
        var win = new AclApiEditorWindow(_apiClient, allApis, editingApi, defaultParentId, defaultType) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowAclDepartmentEditorDialog(IReadOnlyList<AclDepartmentItem> allDepartments, AclDepartmentItem? editingDepartment, string? defaultParentId)
    {
        var win = new AclDepartmentEditorWindow(_apiClient, allDepartments, editingDepartment, defaultParentId) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowOperatingEntityEditorDialog(OperatingEntityItem? editingEntity)
    {
        var win = new OperatingEntityEditorWindow(_apiClient, editingEntity) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public bool ShowAppVersionEditorDialog(AppVersionItem? editingVersion)
    {
        var vm = new AppVersionEditorViewModel(_apiClient, this, editingVersion);
        var win = new AppVersionEditorWindow(vm) { Owner = ActiveOwner() };
        return win.ShowDialog() == true;
    }

    public void ShowAppVersionQrDialog(AppVersionItem version, string resolvedDownloadUrl)
    {
        var win = new AppVersionQrWindow(version, resolvedDownloadUrl, _clipboardService) { Owner = ActiveOwner() };
        win.ShowDialog();
    }
}
