using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Core.Storage;
using ZhengshiWMS.Linux.App.Modules.Acl;
using ZhengshiWMS.Linux.App.Modules.Finance;
using ZhengshiWMS.Linux.App.Modules.Inbound;
using ZhengshiWMS.Linux.App.Modules.Materials;
using ZhengshiWMS.Linux.App.Modules.Outbound;
using ZhengshiWMS.Linux.App.Modules.Partners;
using ZhengshiWMS.Linux.App.Modules.Plan;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.ViewModels;
using ZhengshiWMS.Linux.App.Views;
using ZhengshiWMS.Linux.App.Views.Dialogs;
using ZhengshiWMS.Linux.Infrastructure.Storage;
using ZhengshiWMS.Linux.Infrastructure.SystemInfo;

namespace ZhengshiWMS.Linux.App.Services;

public sealed class AvaloniaDialogService : ILinuxDialogService
{
    private readonly Func<Window?> _ownerProvider;
    private readonly IWmsApiClient _apiClient;
    private readonly SessionManager _sessionManager;
    private readonly IAttachmentFileService _attachmentFileService;
    private readonly IClipboardService _clipboard;
    private readonly HttpClient _httpClient;
    private readonly LinuxSessionStore _sessionStore;
    private readonly IExcelReportExporter _excelExporter;
    private readonly IRedactedLogger _logger;

    public AvaloniaDialogService(
        Func<Window?> ownerProvider,
        IWmsApiClient apiClient,
        SessionManager sessionManager,
        IAttachmentFileService attachmentFileService,
        IClipboardService clipboard,
        HttpClient httpClient,
        LinuxSessionStore sessionStore,
        IExcelReportExporter excelExporter,
        IRedactedLogger logger)
    {
        _ownerProvider = ownerProvider;
        _apiClient = apiClient;
        _sessionManager = sessionManager;
        _attachmentFileService = attachmentFileService;
        _clipboard = clipboard;
        _httpClient = httpClient;
        _sessionStore = sessionStore;
        _excelExporter = excelExporter;
        _logger = logger;
    }

    private Window? Owner => _ownerProvider();

    private async Task<T?> ShowModalAsync<T>(Window dialog)
    {
        var owner = Owner;
        if (owner is not null && owner.IsVisible)
        {
            return await dialog.ShowDialog<T?>(owner);
        }
        var tcs = new TaskCompletionSource<T?>();
        dialog.Closed += (_, _) => tcs.TrySetResult(default);
        dialog.Show();
        return await tcs.Task;
    }

    private async Task ShowModalAsync(Window dialog)
    {
        var owner = Owner;
        if (owner is not null && owner.IsVisible)
        {
            await dialog.ShowDialog(owner);
            return;
        }
        var tcs = new TaskCompletionSource();
        dialog.Closed += (_, _) => tcs.TrySetResult();
        dialog.Show();
        await tcs.Task;
    }

    public Task ShowInfoAsync(string title, string message)
        => ShowModalAsync(new MessageDialogWindow(title, message, MessageDialogKind.Info));

    public Task ShowWarningAsync(string title, string message)
        => ShowModalAsync(new MessageDialogWindow(title, message, MessageDialogKind.Warning));

    public Task ShowErrorAsync(string title, string message)
        => ShowModalAsync(new MessageDialogWindow(title, message, MessageDialogKind.Error));

    public async Task<bool> ConfirmAsync(string title, string message, bool warning = false)
        => await ShowModalAsync<bool>(new MessageDialogWindow(title, message, MessageDialogKind.Confirm, warning));

    public async Task<LinuxTaxConfirmResult> ShowTaxConfirmAsync(LinuxTaxConfirmRequest request)
    {
        var res = await ShowModalAsync<LinuxTaxConfirmResult>(new TaxConfirmWindow(request));
        return res ?? new LinuxTaxConfirmResult(false);
    }

    public async Task<IReadOnlyList<string>?> PickImageFilesAsync(string title = "选择回单图片（支持多选）")
    {
        var storage = Owner?.StorageProvider;
        if (storage is null) return null;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("图片文件") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif"] },
                FilePickerFileTypes.All
            ]
        });

        var paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToList();
        return paths.Count > 0 ? paths : null;
    }

    public async Task<string?> PickFileAsync(string title, IReadOnlyList<string> patterns, string fileTypeLabel)
    {
        var storage = Owner?.StorageProvider;
        if (storage is null) return null;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(fileTypeLabel) { Patterns = patterns.ToArray() },
                FilePickerFileTypes.All
            ]
        });

        return files.Select(f => f.TryGetLocalPath()).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
    }

    public async Task<string?> PickSaveFileAsync(string title, string defaultFileName, string extension, string fileTypeLabel)
    {
        var storage = Owner?.StorageProvider;
        if (storage is null) return null;

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = defaultFileName,
            DefaultExtension = extension,
            FileTypeChoices =
            [
                new FilePickerFileType(fileTypeLabel) { Patterns = [$"*.{extension}"] }
            ]
        });
        return file?.TryGetLocalPath();
    }

    public async Task<IReadOnlyList<MaterialItem>?> PickMaterialsAsync(IReadOnlySet<string>? existingMaterialIds = null)
    {
        var vm = new MaterialPickerViewModel(_apiClient);
        var win = new MaterialPickerWindow(vm);
        return await ShowModalAsync<IReadOnlyList<MaterialItem>>(win);
    }

    public async Task<bool> ShowConfirmReceiptDialogAsync(OutboundOrderItem order)
    {
        var vm = new ConfirmReceiptViewModel(_apiClient, this, order);
        var win = new ConfirmReceiptWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task ShowDeliveryPrintPreviewAsync(DeliveryPrintDocument document)
    {
        var vm = new DeliveryPrintPreviewViewModel(document, _sessionManager, this);
        var win = new DeliveryPrintPreviewWindow(vm);
        await ShowModalAsync(win);
    }

    public async Task ShowOrderQrCodeAsync(OutboundOrderItem order, Func<Task>? onPrintRequested = null)
    {
        var win = new OrderQrWindow(order, _clipboard, onPrintRequested);
        await ShowModalAsync(win);
    }

    public async Task ShowAttachmentsAsync(string title, IReadOnlyList<string> references, int startIndex = 0)
    {
        var win = new AttachmentViewerWindow(title, references, startIndex, _attachmentFileService);
        await ShowModalAsync(win);
    }

    public async Task<bool> ShowChangePasswordDialogAsync()
    {
        var vm = new ChangePasswordViewModel(_apiClient);
        var win = new ChangePasswordWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<string?> ShowQuickSearchDialogAsync(IReadOnlyList<QuickSearchEntry> entries)
    {
        var vm = new QuickSearchViewModel(entries);
        var win = new QuickSearchWindow(vm);
        return await ShowModalAsync<string>(win);
    }

    public async Task ShowPhase0DiagnosticsAsync()
    {
        var env = LinuxDesktopEnvironment.Probe();
        var vm = new Phase0DiagnosticsViewModel(
            env,
            App.LaunchOptions.BackendDecision,
            _httpClient,
            _sessionStore,
            _excelExporter,
            _logger);
        var win = new Phase0DiagnosticsWindow(vm);
        await ShowModalAsync(win);
    }

    public Task<string?> PromptTextAsync(
        string title,
        string prompt,
        string? placeholder = null,
        string confirmButtonText = "确 认",
        bool required = true,
        string requiredMessage = "内容不能为空",
        int maxLength = 300,
        string? initialValue = null)
    {
        var win = new TextPromptWindow(title, prompt, placeholder, confirmButtonText, required, requiredMessage, maxLength, initialValue);
        return ShowModalAsync<string>(win);
    }

    public async Task<bool> ShowOutboundFinanceApproveDialogAsync(OutboundOrderItem order, bool canEditCustomer = false)
    {
        var vm = new OutboundFinanceApproveViewModel(_apiClient, _attachmentFileService, this, order, canEditCustomer);
        var win = new OutboundFinanceApproveWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowOutboundReviseDialogAsync(OutboundOrderItem order)
    {
        var vm = new OutboundReviseViewModel(_apiClient, this, order);
        var win = new OutboundReviseWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowOutboundCorrectDialogAsync(OutboundOrderItem order, bool canEditCustomer = false)
    {
        var vm = new OutboundCorrectViewModel(_apiClient, this, order, canEditCustomer);
        var win = new OutboundCorrectWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowDocumentLockDialogAsync(
        string docLabel,
        IReadOnlyList<string> ids,
        IReadOnlyList<string> codes,
        bool isUnlock,
        Func<DocumentLockRequest, CancellationToken, Task> submitAction)
    {
        var win = new DocumentLockWindow(docLabel, ids, codes, isUnlock, submitAction);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowOutboundRemoveDialogAsync(OutboundOrderItem order)
    {
        var vm = new OutboundRemoveViewModel(_apiClient, order.Id, order.Code);
        var win = new OutboundRemoveWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task ShowReportPrintPreviewAsync(ReportPrintDocument document)
    {
        var vm = new ReportPrintPreviewViewModel(document, _sessionManager, this);
        var win = new ReportPrintPreviewWindow(vm);
        await ShowModalAsync(win);
    }

    public async Task<bool> ShowInboundQuickDialogAsync(InboundReceiptItem? editingReceipt = null)
    {
        var vm = new InboundQuickViewModel(_apiClient, this, editingReceipt);
        var win = new InboundQuickWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowInboundFastDialogAsync(bool canEditSupplier = false, bool canEditCustomer = false)
    {
        var vm = new InboundFastViewModel(_apiClient, this, canEditSupplier, canEditCustomer);
        var win = new InboundFastWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowInboundFinanceApproveDialogAsync(InboundReceiptItem receipt, bool canEditSupplier = false, bool canEditCustomer = false)
    {
        var vm = new InboundFinanceApproveViewModel(_apiClient, _attachmentFileService, this, receipt, canEditSupplier, canEditCustomer);
        var win = new InboundFinanceApproveWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowInboundReviseDialogAsync(InboundReceiptItem receipt)
    {
        var vm = new InboundReviseViewModel(_apiClient, this, receipt);
        var win = new InboundReviseWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowInboundCorrectDialogAsync(InboundReceiptItem receipt)
    {
        var vm = new InboundCorrectViewModel(_apiClient, this, receipt);
        var win = new InboundCorrectWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task ShowInboundRecordDialogAsync(InboundReceiptItem receipt, bool canViewPrice)
    {
        var vm = new InboundRecordViewModel(_apiClient, receipt, canViewPrice);
        var win = new InboundRecordWindow(vm);
        await ShowModalAsync(win);
    }

    public async Task<bool> ShowInboundRemoveDialogAsync(InboundReceiptItem receipt)
    {
        var vm = new InboundRemoveViewModel(_apiClient, receipt.Id, receipt.Code);
        var win = new InboundRemoveWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowCustomerEditDialogAsync(CustomerItem? editing = null)
    {
        var vm = new PartnerEditViewModel(_apiClient, editing);
        var win = new PartnerEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowSupplierEditDialogAsync(SupplierItem? editing = null)
    {
        var vm = new PartnerEditViewModel(_apiClient, editing);
        var win = new PartnerEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowCarrierEditDialogAsync(CarrierItem? editing = null)
    {
        var vm = new PartnerEditViewModel(_apiClient, editing);
        var win = new PartnerEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowPartnerLedgerDialogAsync(PartnerLedgerTarget target)
    {
        var vm = new PartnerLedgerViewModel(_apiClient, this, target);
        var win = new PartnerLedgerWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowAcceptanceEditDialogAsync(CustomerAcceptanceItem? editing = null)
    {
        var vm = new AcceptanceEditViewModel(_apiClient, this, editing);
        var win = new AcceptanceEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowAcceptanceRedeemDialogAsync(CustomerAcceptanceItem item)
    {
        var vm = new AcceptanceRedeemViewModel(_apiClient, this, item);
        var win = new AcceptanceRedeemWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowCustomerInvoiceEditDialogAsync(CustomerInvoiceItem? editing = null)
    {
        var vm = new InvoiceEditViewModel(_apiClient, this, editing);
        var win = new InvoiceEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowSupplierInvoiceEditDialogAsync(SupplierInvoiceItem? editing = null)
    {
        var vm = new InvoiceEditViewModel(_apiClient, this, editing);
        var win = new InvoiceEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowInvoiceOpeningDialogAsync(string side, InvoiceReconciliationPartner partner)
    {
        var vm = new InvoiceOpeningViewModel(_apiClient, side, partner);
        var win = new InvoiceOpeningWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowMaterialEditDialogAsync(MaterialItem? editing = null)
    {
        var vm = new MaterialEditViewModel(_apiClient, editing);
        var win = new MaterialEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task ShowMaterialPricesDialogAsync(MaterialItem material, bool canEdit)
    {
        var vm = new MaterialPricesViewModel(_apiClient, this, material, canEdit);
        var win = new MaterialPricesWindow(vm);
        await ShowModalAsync(win);
    }

    public async Task<bool> ShowMaterialQuoteEditDialogAsync(NewCustomerMaterialItem? delivery, MaterialQuoteItem? existing)
    {
        var vm = existing is not null
            ? new MaterialQuoteEditViewModel(_apiClient, existing)
            : new MaterialQuoteEditViewModel(_apiClient, delivery!);
        var win = new MaterialQuoteEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowPlanEditDialogAsync(PlanItem? editing = null)
    {
        var vm = new PlanEditViewModel(_apiClient, this, editing);
        var win = new PlanEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowAclCheckListDialogAsync(string title, string subtitle, IEnumerable<AclCheckOptionVm> options, Func<IReadOnlyList<string>, Task> saveAction)
    {
        var vm = new AclCheckListViewModel(title, subtitle, options, saveAction);
        var win = new AclCheckListWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowAclUserEditDialogAsync(AclUserItem? editing = null)
    {
        var vm = new AclUserEditViewModel(_apiClient, editing);
        var win = new AclUserEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowAclNodeEditDialogAsync(AclTreeKind kind, string parentId, MenuNode? menu, AclApiItem? api, AclDepartmentItem? dept)
    {
        var vm = new AclNodeEditViewModel(_apiClient, kind, parentId, menu, api, dept);
        var win = new AclNodeEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowOperatingEntityEditDialogAsync(OperatingEntityItem? editing = null)
    {
        var vm = new AclOperatingEntityEditViewModel(_apiClient, editing);
        var win = new AclOperatingEntityEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }

    public async Task<bool> ShowAppVersionEditDialogAsync(AppVersionItem? editing = null)
    {
        var vm = new AclAppVersionEditViewModel(_apiClient, this, editing);
        var win = new AclAppVersionEditWindow(vm);
        return await ShowModalAsync<bool>(win);
    }
}
