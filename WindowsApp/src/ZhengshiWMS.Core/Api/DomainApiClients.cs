using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Api;

public interface IAuthApiClient
{
    Task<LoginData> LoginAsync(string mobile, string password, CancellationToken ct = default);
    Task LogoutAsync(CancellationToken ct = default);
    Task<UserProfile> GetProfileAsync(CancellationToken ct = default);
    Task ChangePasswordAsync(string oldPassword, string newPassword, CancellationToken ct = default);
    Task<AccountPermissions> GetPermissionsAsync(CancellationToken ct = default);
    Task<AppVersionCheckData> CheckAppVersionAsync(string platform, long versionCode, string versionName, string appId, CancellationToken ct = default);
}

public interface IMasterDataApiClient
{
    Task<IReadOnlyList<CustomerItem>> GetCustomersAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SupplierItem>> GetSuppliersAsync(CancellationToken ct = default);
    Task<PaginateData<CarrierItem>> GetCarriersAsync(int page = 1, int size = 100, string? name = null, CancellationToken ct = default);
    Task<IReadOnlyList<OperatingEntityOption>> GetOperatingEntityOptionsAsync(string status = "active", CancellationToken ct = default);
    Task<PaginateData<MaterialItem>> GetMaterialsAsync(int page, int size, MaterialQueryFilters? filters = null, CancellationToken ct = default);
    Task<IReadOnlyList<MaterialPriceItem>> GetMaterialPricesAsync(string materialId, string? customerId, CancellationToken ct = default);
    Task DeleteMaterialPriceAsync(string materialId, string customerId, decimal price, CancellationToken ct = default);
    Task<IReadOnlyList<MaterialLatestPriceItem>> GetLatestMaterialPricesAsync(string customerId, IReadOnlyList<string> materialIds, CancellationToken ct = default);
}

public interface IInboundApiClient
{
    Task<PaginateData<InboundReceiptItem>> GetInboundReceiptsAsync(InboundReceiptsQuery query, CancellationToken ct = default);
    Task<InboundReceiptCreateData> AddInboundReceiptAsync(InboundReceiptAddRequest request, CancellationToken ct = default);
    Task UpdateInboundReceiptAsync(InboundReceiptUpdateRequest request, CancellationToken ct = default);
    Task<InboundReceiptCreateData> FastAddInboundReceiptAsync(InboundFastRequest request, CancellationToken ct = default);
    Task FinanceApproveInboundAsync(InboundFinanceApproveRequest request, CancellationToken ct = default);
    Task FinanceRejectInboundAsync(InboundFinanceRejectRequest request, CancellationToken ct = default);
    Task<InboundRemovePreview> GetInboundRemovePreviewAsync(string id, CancellationToken ct = default);
    Task RemoveInboundReceiptAsync(string id, string previewToken, CancellationToken ct = default);
    Task<IReadOnlyList<InboundReceivedRecord>> GetInboundReceivedRecordsAsync(string inboundReceiptId, CancellationToken ct = default);
    Task ReviseInboundReceiptAsync(InboundReceiptReviseRequest request, CancellationToken ct = default);
    Task CorrectInboundReceiptAsync(InboundReceiptCorrectRequest request, CancellationToken ct = default);
    Task LockInboundReceiptsAsync(DocumentLockRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<InboundPartnerMaterialItem>> GetInboundPartnerMaterialsAsync(string? type, string? supplierId, string? customerId, string? keyword = null, int limit = 60, CancellationToken ct = default);
    Task<IReadOnlyList<InboundRecentSupplierItem>> GetInboundRecentSuppliersAsync(int days = 5, int limit = 6, CancellationToken ct = default);
    Task<IReadOnlyList<InboundLatestPriceItem>> GetInboundLatestPricesAsync(InboundLatestPricesRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<InboundPriceHistoryItem>> GetInboundPriceHistoryAsync(string type, string materialId, string? supplierId, string? customerId, CancellationToken ct = default);
    Task<IReadOnlyList<InboundSummaryRecord>> GetInboundSummaryAsync(InboundSummaryQuery query, CancellationToken ct = default);
}

public interface IOutboundApiClient
{
    Task<PaginateData<OutboundOrderItem>> GetOutboundOrdersAsync(OutboundOrdersQuery query, CancellationToken ct = default);
    Task<PaginateData<OutboundOrderItem>> GetOutboundOrdersWithMaterialsAsync(OutboundOrdersQuery query, CancellationToken ct = default);
    Task<OutboundOrderItem?> FindOutboundByCodeAsync(string code, CancellationToken ct = default);
    Task<IReadOnlyList<OutboundOrderMaterial>> GetOutboundMaterialsAsync(string orderCode, CancellationToken ct = default);
    Task<IReadOnlyList<OutboundCustomerMaterialItem>> GetCustomerMaterialsAsync(string customerId, string? keyword = null, int limit = 60, CancellationToken ct = default);
    Task<IReadOnlyList<OutboundRecentCustomerItem>> GetRecentCustomersAsync(int days = 5, int limit = 5, CancellationToken ct = default);
    Task<OutboundDispatchData> DispatchOutboundAsync(OutboundDispatchRequest request, CancellationToken ct = default);
    Task UpdateDispatchOutboundAsync(OutboundDispatchUpdateRequest request, CancellationToken ct = default);
    Task ReceiptOutboundAsync(OutboundOrderReceiptRequest request, CancellationToken ct = default);
    Task FastDepartureOutboundAsync(FastOutboundRequest request, CancellationToken ct = default);
    Task FinanceApproveOutboundAsync(OutboundFinanceApproveRequest request, CancellationToken ct = default);
    Task FinanceRejectOutboundAsync(OutboundFinanceRejectRequest request, CancellationToken ct = default);
    Task ReviseOutboundAsync(OutboundOrderReviseRequest request, CancellationToken ct = default);
    Task CorrectOutboundAsync(OutboundOrderCorrectRequest request, CancellationToken ct = default);
    Task LockOutboundAsync(DocumentLockRequest request, CancellationToken ct = default);
    Task<OutboundRemovePreview> GetOutboundRemovePreviewAsync(string id, CancellationToken ct = default);
    Task RemoveOutboundAsync(string id, string previewToken, CancellationToken ct = default);
    Task<IReadOnlyList<OutboundOrderRecord>> GetOutboundSummaryAsync(OutboundSummaryQuery query, CancellationToken ct = default);
}

public interface IMediaApiClient
{
    Task<string> UploadScopedImageAsync(string filePath, string scope, CancellationToken ct = default);
    Task<PaginateData<ImageLibraryItem>> GetImagesAsync(ImageLibraryQuery query, CancellationToken ct = default);
    Task RemoveImageAsync(string key, CancellationToken ct = default);
    string BuildImageUrl(string reference, string? thumbSuffix = null);
    Task<byte[]> DownloadImageAsync(string imageReference, CancellationToken ct = default);
    Task<byte[]> DownloadAttachmentAsync(string reference, IProgress<double>? progress = null, CancellationToken ct = default);
    Task DownloadFileAsync(string absoluteOrRelativeUrl, string destinationFilePath, long maxBytes = 250 * 1024 * 1024, IProgress<double>? progress = null, CancellationToken ct = default);
}

public interface IMaterialApiClient
{
    Task<MaterialItem> GetMaterialInfoAsync(string id, CancellationToken ct = default);
    Task AddMaterialAsync(MaterialSaveRequest request, CancellationToken ct = default);
    Task UpdateMaterialAsync(MaterialSaveRequest request, CancellationToken ct = default);
    Task RemoveMaterialAsync(string id, CancellationToken ct = default);

    Task<PaginateData<NewCustomerMaterialItem>> GetNewCustomerMaterialsAsync(NewCustomerMaterialQuery query, CancellationToken ct = default);
    Task<BinaryDownloadResult> ExportNewDeliveryQuotesAsync(NewCustomerMaterialExportRequest request, CancellationToken ct = default);
    Task<MaterialDeliveryRebuildTask> TriggerMaterialDeliveryRebuildAsync(CancellationToken ct = default);
    Task<MaterialDeliveryRebuildTask?> GetLatestMaterialDeliveryRebuildTaskAsync(CancellationToken ct = default);
    Task<PaginateData<MaterialDeliveryRebuildTask>> GetMaterialDeliveryRebuildTasksAsync(int page = 1, int size = 20, string? status = null, CancellationToken ct = default);

    Task<PaginateData<MaterialQuoteItem>> GetMaterialQuotesAsync(MaterialQuotePageQuery query, CancellationToken ct = default);
    Task<MaterialQuoteItem> GetMaterialQuoteInfoAsync(string id, CancellationToken ct = default);
    Task<MaterialQuoteItem> AddMaterialQuoteAsync(MaterialQuoteSaveRequest request, CancellationToken ct = default);
    Task<MaterialQuoteItem> UpdateMaterialQuoteAsync(MaterialQuoteSaveRequest request, CancellationToken ct = default);
    Task<MaterialQuoteItem> SubmitMaterialQuoteAsync(string id, CancellationToken ct = default);
    Task<BinaryDownloadResult> ExportMaterialQuoteAsync(string id, CancellationToken ct = default);
    Task<MaterialQuoteItem> PriceMaterialQuoteAsync(MaterialQuotePriceRequest request, CancellationToken ct = default);
    Task VoidMaterialQuoteAsync(string id, CancellationToken ct = default);
}

public interface IPlanApiClient
{
    Task<PaginateData<PlanItem>> GetPlansAsync(PlanPageQuery query, CancellationToken ct = default);
    Task AddPlanAsync(PlanAddRequest request, CancellationToken ct = default);
    Task UpdatePlanAsync(PlanUpdateRequest request, CancellationToken ct = default);
    Task UpdatePlanStatusAsync(string id, string status, CancellationToken ct = default);
    Task RemovePlanAsync(string id, CancellationToken ct = default);
}

public interface IAclApiClient
{
    // 用户
    Task<PaginateData<AclUserItem>> GetUsersAsync(AclUserPageQuery query, CancellationToken ct = default);
    Task AddUserAsync(AclUserAddRequest request, CancellationToken ct = default);
    Task UpdateUserAsync(AclUserUpdateRequest request, CancellationToken ct = default);
    Task ResetUserPasswordAsync(string id, string newPassword, CancellationToken ct = default);
    Task UpdateUsersStatusAsync(IReadOnlyList<string> ids, string status, CancellationToken ct = default);
    Task UpdateUserRolesAsync(string id, IReadOnlyList<string> roleIds, CancellationToken ct = default);
    Task RemoveUserHardAsync(string id, CancellationToken ct = default);

    // 角色
    Task<PaginateData<AclRoleItem>> GetRolesPageAsync(AclRolePageQuery query, CancellationToken ct = default);
    Task<IReadOnlyList<AclRoleItem>> GetRolesListAsync(string? name = null, CancellationToken ct = default);
    Task AddRoleAsync(AclRoleSaveRequest request, CancellationToken ct = default);
    Task UpdateRoleAsync(AclRoleSaveRequest request, CancellationToken ct = default);
    Task UpdateRolesStatusAsync(IReadOnlyList<string> ids, string status, CancellationToken ct = default);
    Task RemoveRoleHardAsync(string id, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetRoleMenusAsync(string roleId, CancellationToken ct = default);
    Task AssignRoleMenusAsync(string roleId, IReadOnlyList<string> menuIds, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetRoleApisAsync(string roleId, CancellationToken ct = default);
    Task AssignRoleApisAsync(string roleId, IReadOnlyList<string> apiIds, CancellationToken ct = default);

    // 菜单
    Task<IReadOnlyList<MenuNode>> GetAllMenusAsync(CancellationToken ct = default);
    Task AddMenuAsync(MenuNode request, CancellationToken ct = default);
    Task UpdateMenuAsync(MenuNode request, CancellationToken ct = default);
    Task RemoveMenuAsync(string id, CancellationToken ct = default);

    // 接口
    Task<IReadOnlyList<AclApiItem>> GetAllApisAsync(CancellationToken ct = default);
    Task AddApiAsync(AclApiSaveRequest request, CancellationToken ct = default);
    Task UpdateApiAsync(AclApiSaveRequest request, CancellationToken ct = default);
    Task RemoveApiAsync(string id, CancellationToken ct = default);

    // 部门
    Task<IReadOnlyList<AclDepartmentItem>> GetAllDepartmentsAsync(CancellationToken ct = default);
    Task AddDepartmentAsync(AclDepartmentSaveRequest request, CancellationToken ct = default);
    Task UpdateDepartmentAsync(AclDepartmentSaveRequest request, CancellationToken ct = default);
    Task RemoveDepartmentAsync(string id, CancellationToken ct = default);

    // 经营主体
    Task<PaginateData<OperatingEntityItem>> GetOperatingEntitiesAsync(OperatingEntityPageQuery query, CancellationToken ct = default);
    Task<OperatingEntityItem> AddOperatingEntityAsync(OperatingEntitySaveRequest request, CancellationToken ct = default);
    Task<OperatingEntityItem> UpdateOperatingEntityAsync(OperatingEntitySaveRequest request, CancellationToken ct = default);
    Task UpdateOperatingEntityStatusAsync(string id, string status, CancellationToken ct = default);
    Task SetDefaultOperatingEntityAsync(string id, CancellationToken ct = default);
    Task RemoveOperatingEntityAsync(string id, CancellationToken ct = default);

    // 客户端版本管理
    Task<AppVersionPageData> GetAppVersionsAsync(AppVersionPageQuery query, CancellationToken ct = default);
    Task<AppVersionItem> AddAppVersionAsync(AppVersionSaveRequest request, CancellationToken ct = default);
    Task<AppVersionItem> UpdateAppVersionAsync(AppVersionSaveRequest request, CancellationToken ct = default);
    Task UpdateAppVersionStatusAsync(string id, string status, CancellationToken ct = default);
    Task RemoveAppVersionAsync(string id, CancellationToken ct = default);
    Task<AppVersionUploadData> UploadAppVersionPackageAsync(string filePath, string platform, IProgress<double>? progress = null, CancellationToken ct = default);
}

public interface IPartnerApiClient
{
    Task<PaginateData<CustomerItem>> GetCustomerPageAsync(CustomerPageQuery query, CancellationToken ct = default);
    Task AddCustomerAsync(CustomerSaveRequest request, CancellationToken ct = default);
    Task UpdateCustomerAsync(CustomerSaveRequest request, CancellationToken ct = default);
    Task UpdateCustomerStatusAsync(string id, string status, CancellationToken ct = default);
    Task SetCustomerReconciledDateAsync(string id, string? reconciledUntilDate, CancellationToken ct = default);
    Task SetCustomerDefaultTaxModeAsync(string id, string defaultTaxMode, CancellationToken ct = default);
    Task RecountCustomerReceivablesAsync(CancellationToken ct = default);
    Task<PaginateData<CustomerTransactionItem>> GetCustomerTransactionsAsync(string customerId, int page = 1, int size = 20, CancellationToken ct = default);
    Task AddCustomerTransactionAsync(CustomerTransactionAddRequest request, CancellationToken ct = default);

    Task<PaginateData<SupplierItem>> GetSupplierPageAsync(SupplierPageQuery query, CancellationToken ct = default);
    Task AddSupplierAsync(SupplierSaveRequest request, CancellationToken ct = default);
    Task UpdateSupplierAsync(SupplierSaveRequest request, CancellationToken ct = default);
    Task UpdateSupplierStatusAsync(string id, string status, CancellationToken ct = default);
    Task SetSupplierReconciledDateAsync(string id, string? reconciledUntilDate, CancellationToken ct = default);
    Task SetSupplierDefaultTaxModeAsync(string id, string defaultTaxMode, CancellationToken ct = default);
    Task<PartnerTransactionPageData> GetSupplierTransactionsAsync(string supplierId, int page = 1, int size = 20, CancellationToken ct = default);
    Task AddSupplierTransactionAsync(SupplierTransactionAddRequest request, CancellationToken ct = default);

    Task<PaginateData<CarrierItem>> GetCarrierPageAsync(CarrierPageQuery query, CancellationToken ct = default);
    Task AddCarrierAsync(CarrierSaveRequest request, CancellationToken ct = default);
    Task UpdateCarrierAsync(CarrierSaveRequest request, CancellationToken ct = default);
    Task UpdateCarrierStatusAsync(string id, string status, CancellationToken ct = default);
    Task<PartnerTransactionPageData> GetCarrierTransactionsAsync(string carrierId, int page = 1, int size = 20, CancellationToken ct = default);
    Task AddCarrierTransactionAsync(CarrierTransactionAddRequest request, CancellationToken ct = default);
}

public interface IFinanceApiClient
{
    Task<CustomerAcceptancePageData> GetCustomerAcceptancesAsync(CustomerDocumentPageQuery query, CancellationToken ct = default);
    Task<CustomerAcceptanceItem> GetCustomerAcceptanceDetailAsync(string id, CancellationToken ct = default);
    Task<CustomerAcceptanceItem> AddCustomerAcceptanceAsync(CustomerAcceptanceSaveRequest request, CancellationToken ct = default);
    Task<CustomerAcceptanceItem> UpdateCustomerAcceptanceAsync(CustomerAcceptanceSaveRequest request, CancellationToken ct = default);
    Task<CustomerAcceptanceItem> RedeemCustomerAcceptanceAsync(CustomerAcceptanceRedeemRequest request, CancellationToken ct = default);
    Task<CustomerAcceptanceItem> ReverseCustomerAcceptanceAsync(CustomerDocumentVoidRequest request, CancellationToken ct = default);
    Task<CustomerAcceptanceItem> VoidCustomerAcceptanceAsync(CustomerDocumentVoidRequest request, CancellationToken ct = default);
    Task<PaginateData<CustomerAcceptancePaymentItem>> GetCustomerAcceptancePaymentsAsync(string customerId, decimal amount, int page = 1, int size = 20, CancellationToken ct = default);

    Task<CustomerInvoicePageData> GetCustomerInvoicesAsync(CustomerDocumentPageQuery query, CancellationToken ct = default);
    Task<CustomerInvoiceItem> GetCustomerInvoiceDetailAsync(string id, CancellationToken ct = default);
    Task<CustomerInvoiceItem> AddCustomerInvoiceAsync(CustomerInvoiceSaveRequest request, CancellationToken ct = default);
    Task<CustomerInvoiceItem> UpdateCustomerInvoiceAsync(CustomerInvoiceSaveRequest request, CancellationToken ct = default);
    Task<CustomerInvoiceItem> VoidCustomerInvoiceAsync(CustomerDocumentVoidRequest request, CancellationToken ct = default);

    Task<SupplierInvoicePageData> GetSupplierInvoicesAsync(SupplierInvoicePageQuery query, CancellationToken ct = default);
    Task<SupplierInvoiceItem> GetSupplierInvoiceDetailAsync(string id, CancellationToken ct = default);
    Task<SupplierInvoiceItem> AddSupplierInvoiceAsync(SupplierInvoiceSaveRequest request, CancellationToken ct = default);
    Task<SupplierInvoiceItem> UpdateSupplierInvoiceAsync(SupplierInvoiceSaveRequest request, CancellationToken ct = default);
    Task<SupplierInvoiceItem> VoidSupplierInvoiceAsync(CustomerDocumentVoidRequest request, CancellationToken ct = default);

    Task<IReadOnlyList<InvoiceOpeningItem>> GetInvoiceOpeningsAsync(string partnerType, string? partnerId = null, CancellationToken ct = default);
    Task<InvoiceOpeningItem> SaveInvoiceOpeningAsync(InvoiceOpeningSaveRequest request, CancellationToken ct = default);
    Task<InvoiceReconciliationData> GetInvoiceReconciliationAsync(InvoiceReconciliationQuery query, CancellationToken ct = default);
}
