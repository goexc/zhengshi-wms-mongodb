namespace ZhengshiWMS.Core.Api;

public readonly record struct ApiRouteContract(string Method, string Path);

/// <summary>
/// 静态 API 路由注册表：供 WmsApiClient 调用、单元测试与跨端契约校检脚本 verify-contracts.mjs 共同消费。
/// 所有新增路由必须同步登记到 RegisteredRoutes 并以 api/main.api 为唯一真源。
/// </summary>
public static class ApiRoutes
{
    // 认证与账号
    public const string AuthLogin = "/auth/login";
    public const string AuthLogout = "/auth/logout";
    public const string AccountProfile = "/account/profile";
    public const string AccountPassword = "/account/password";
    public const string AccountMenu = "/account/menu";

    // 客户端版本检测与管理
    public const string AppVersionCheck = "/app/version/check";
    public const string AppVersion = "/app/version";
    public const string AppVersionStatus = "/app/version/status";
    public const string AppVersionUpload = "/app/version/upload";
    public const string AppVersionDownload = "/app/version/download";

    // 权限管理（用户、角色、菜单、接口、部门、经营主体）
    public const string User = "/user";
    public const string UserPassword = "/user/password";
    public const string UserStatus = "/user/status";
    public const string UserRoles = "/user/roles";

    public const string Role = "/role";
    public const string RoleList = "/role/list";
    public const string RoleStatus = "/role/status";
    public const string RoleMenus = "/role/menus";
    public const string RoleApis = "/role/apis";

    public const string MenuList = "/menu/list";
    public const string Menu = "/menu";

    public const string ApiCatalog = "/api";

    public const string Department = "/department";

    public const string OperatingEntity = "/operating-entity";
    public const string OperatingEntityStatus = "/operating-entity/status";
    public const string OperatingEntityDefault = "/operating-entity/default";

    // 主数据与往来伙伴
    public const string CustomerList = "/customer/list";
    public const string CustomerPage = "/customer";
    public const string CustomerStatus = "/customer/status";
    public const string CustomerReconciledDate = "/customer/reconciled-date";
    public const string CustomerDefaultTaxMode = "/customer/default-tax-mode";
    public const string CustomerRecount = "/customer/recount";
    public const string CustomerTransaction = "/customer/transaction";

    public const string SupplierList = "/supplier/list";
    public const string SupplierPage = "/supplier";
    public const string SupplierStatus = "/supplier/status";
    public const string SupplierReconciledDate = "/supplier/reconciled-date";
    public const string SupplierDefaultTaxMode = "/supplier/default-tax-mode";
    public const string SupplierTransaction = "/supplier/transaction";

    public const string CarrierPage = "/carrier";
    public const string CarrierStatus = "/carrier/status";
    public const string CarrierTransaction = "/carrier/transaction";

    public const string OperatingEntityOptions = "/operating-entity/options";

    // 物料与客户新料报价
    public const string MaterialPage = "/material";
    public const string MaterialInfo = "/material/info";
    public const string MaterialPrices = "/material/price";
    public const string MaterialLatestPrices = "/material/price/latest";
    public const string MaterialNewDelivery = "/material/new_delivery";
    public const string MaterialNewDeliveryQuoteExport = "/material/new_delivery/quote/export";
    public const string MaterialNewDeliveryRebuild = "/material/new_delivery/rebuild";
    public const string MaterialNewDeliveryRebuildTasks = "/material/new_delivery/rebuild/tasks";
    public const string MaterialNewDeliveryRebuildLatest = "/material/new_delivery/rebuild/latest";
    public const string MaterialQuote = "/material/quote";
    public const string MaterialQuoteInfo = "/material/quote/info";
    public const string MaterialQuoteSubmit = "/material/quote/submit";
    public const string MaterialQuoteExport = "/material/quote/export";
    public const string MaterialQuotePrice = "/material/quote/price";
    public const string MaterialQuoteVoid = "/material/quote/void";

    // 计划管理
    public const string Plan = "/plan";
    public const string PlanStatus = "/plan/status";

    // 客户财务（承兑、销项发票、进项发票与发票差额对账）
    public const string CustomerAcceptance = "/customer/acceptance";
    public const string CustomerAcceptanceDetail = "/customer/acceptance/detail";
    public const string CustomerAcceptanceRedeem = "/customer/acceptance/redeem";
    public const string CustomerAcceptanceVoid = "/customer/acceptance/void";
    public const string CustomerAcceptanceReverse = "/customer/acceptance/reverse";
    public const string CustomerAcceptancePayments = "/customer/acceptance/payments";

    public const string CustomerInvoice = "/customer/invoice";
    public const string CustomerInvoiceDetail = "/customer/invoice/detail";
    public const string CustomerInvoiceVoid = "/customer/invoice/void";

    public const string SupplierInvoice = "/supplier/invoice";
    public const string SupplierInvoiceDetail = "/supplier/invoice/detail";
    public const string SupplierInvoiceVoid = "/supplier/invoice/void";

    public const string FinanceInvoiceOpening = "/finance/invoice/opening";
    public const string FinanceInvoiceReconciliation = "/finance/invoice/reconciliation";

    // 入库业务
    public const string InboundReceipt = "/inbound/receipt";
    public const string InboundReceiptFast = "/inbound/receipt/fast";
    public const string InboundReceiptFinanceApprove = "/inbound/receipt/finance-approve";
    public const string InboundReceiptFinanceReject = "/inbound/receipt/finance-reject";
    public const string InboundReceiptRemovePreview = "/inbound/receipt/remove-preview";
    public const string InboundReceiptReceiveRecords = "/inbound/receipt/receive";
    public const string InboundReceiptRevise = "/inbound/receipt/revise";
    public const string InboundReceiptCorrect = "/inbound/receipt/correct";
    public const string InboundReceiptLock = "/inbound/receipt/lock";
    public const string InboundReceiptPartnerMaterials = "/inbound/receipt/partner-materials";
    public const string InboundReceiptRecentSuppliers = "/inbound/receipt/recent-suppliers";
    public const string InboundReceiptLatestPrices = "/inbound/receipt/latest-prices";
    public const string InboundReceiptPriceHistory = "/inbound/receipt/price-history";
    public const string InboundReceiptSummary = "/inbound/receipt/summary";

    // 出库业务
    public const string OutboundPage = "/outbound/page";
    public const string OutboundPage2 = "/outbound/page2";
    public const string OutboundMaterials = "/outbound/materials";
    public const string OutboundCustomerMaterials = "/outbound/customer-materials";
    public const string OutboundRecentCustomers = "/outbound/recent-customers";
    public const string OutboundDispatch = "/outbound/dispatch";
    public const string OutboundReceipt = "/outbound/receipt";
    public const string OutboundFastDeparture = "/outbound/fast_departure";
    public const string OutboundFinanceApprove = "/outbound/finance-approve";
    public const string OutboundFinanceReject = "/outbound/finance-reject";
    public const string OutboundRevise = "/outbound/revise";
    public const string OutboundCorrect = "/outbound/correct";
    public const string OutboundLock = "/outbound/lock";
    public const string OutboundRemovePreview = "/outbound/remove-preview";
    public const string OutboundRemove = "/outbound";
    public const string OutboundSummary = "/outbound/summary";

    // 图片与附件
    public const string ImagesUpload = "/images";

    public static readonly IReadOnlyList<ApiRouteContract> RegisteredRoutes =
    [
        // 认证与账号
        new("POST", AuthLogin),
        new("POST", AuthLogout),
        new("GET", AccountProfile),
        new("PATCH", AccountPassword),
        new("GET", AccountMenu),

        // 客户端版本检测与管理
        new("GET", AppVersionCheck),
        new("GET", AppVersion),
        new("POST", AppVersion),
        new("PUT", AppVersion),
        new("PATCH", AppVersionStatus),
        new("DELETE", AppVersion),
        new("POST", AppVersionUpload),
        new("GET", AppVersionDownload),

        // 权限管理（用户、角色、菜单、接口、部门、经营主体）
        new("GET", User),
        new("POST", User),
        new("PUT", User),
        new("DELETE", User),
        new("PATCH", UserPassword),
        new("PATCH", UserStatus),
        new("PATCH", UserRoles),

        new("GET", Role),
        new("GET", RoleList),
        new("POST", Role),
        new("PUT", Role),
        new("DELETE", Role),
        new("PATCH", RoleStatus),
        new("GET", RoleMenus),
        new("POST", RoleMenus),
        new("GET", RoleApis),
        new("POST", RoleApis),

        new("GET", MenuList),
        new("POST", Menu),
        new("PUT", Menu),
        new("DELETE", Menu),

        new("GET", ApiCatalog),
        new("POST", ApiCatalog),
        new("PUT", ApiCatalog),
        new("DELETE", ApiCatalog),

        new("GET", Department),
        new("POST", Department),
        new("PUT", Department),
        new("DELETE", Department),

        new("GET", OperatingEntity),
        new("POST", OperatingEntity),
        new("PUT", OperatingEntity),
        new("PATCH", OperatingEntityStatus),
        new("PATCH", OperatingEntityDefault),
        new("DELETE", OperatingEntity),

        // 主数据与往来伙伴
        new("GET", CustomerList),
        new("GET", CustomerPage),
        new("POST", CustomerPage),
        new("PUT", CustomerPage),
        new("PATCH", CustomerStatus),
        new("PATCH", CustomerReconciledDate),
        new("PATCH", CustomerDefaultTaxMode),
        new("POST", CustomerRecount),
        new("GET", CustomerTransaction),
        new("POST", CustomerTransaction),

        new("GET", SupplierList),
        new("GET", SupplierPage),
        new("POST", SupplierPage),
        new("PUT", SupplierPage),
        new("PATCH", SupplierStatus),
        new("PATCH", SupplierReconciledDate),
        new("PATCH", SupplierDefaultTaxMode),
        new("GET", SupplierTransaction),
        new("POST", SupplierTransaction),

        new("GET", CarrierPage),
        new("POST", CarrierPage),
        new("PUT", CarrierPage),
        new("PATCH", CarrierStatus),
        new("GET", CarrierTransaction),
        new("POST", CarrierTransaction),

        new("GET", OperatingEntityOptions),

        // 物料与客户新料报价
        new("GET", MaterialPage),
        new("POST", MaterialPage),
        new("PUT", MaterialPage),
        new("DELETE", MaterialPage),
        new("GET", MaterialInfo),
        new("GET", MaterialPrices),
        new("DELETE", MaterialPrices),
        new("POST", MaterialLatestPrices),
        new("GET", MaterialNewDelivery),
        new("POST", MaterialNewDeliveryQuoteExport),
        new("POST", MaterialNewDeliveryRebuild),
        new("GET", MaterialNewDeliveryRebuildTasks),
        new("GET", MaterialNewDeliveryRebuildLatest),
        new("GET", MaterialQuote),
        new("POST", MaterialQuote),
        new("PUT", MaterialQuote),
        new("GET", MaterialQuoteInfo),
        new("POST", MaterialQuoteSubmit),
        new("POST", MaterialQuoteExport),
        new("POST", MaterialQuotePrice),
        new("PATCH", MaterialQuoteVoid),

        // 计划管理
        new("GET", Plan),
        new("POST", Plan),
        new("PUT", Plan),
        new("DELETE", Plan),
        new("PATCH", PlanStatus),

        // 客户财务
        new("GET", CustomerAcceptance),
        new("POST", CustomerAcceptance),
        new("PUT", CustomerAcceptance),
        new("GET", CustomerAcceptanceDetail),
        new("POST", CustomerAcceptanceRedeem),
        new("POST", CustomerAcceptanceVoid),
        new("POST", CustomerAcceptanceReverse),
        new("GET", CustomerAcceptancePayments),

        new("GET", CustomerInvoice),
        new("POST", CustomerInvoice),
        new("PUT", CustomerInvoice),
        new("GET", CustomerInvoiceDetail),
        new("POST", CustomerInvoiceVoid),

        new("GET", SupplierInvoice),
        new("POST", SupplierInvoice),
        new("PUT", SupplierInvoice),
        new("GET", SupplierInvoiceDetail),
        new("POST", SupplierInvoiceVoid),

        new("GET", FinanceInvoiceOpening),
        new("PUT", FinanceInvoiceOpening),
        new("GET", FinanceInvoiceReconciliation),

        // 入库业务
        new("GET", InboundReceipt),
        new("POST", InboundReceipt),
        new("PUT", InboundReceipt),
        new("DELETE", InboundReceipt),
        new("POST", InboundReceiptFast),
        new("POST", InboundReceiptFinanceApprove),
        new("POST", InboundReceiptFinanceReject),
        new("GET", InboundReceiptRemovePreview),
        new("GET", InboundReceiptReceiveRecords),
        new("PATCH", InboundReceiptRevise),
        new("PATCH", InboundReceiptCorrect),
        new("PATCH", InboundReceiptLock),
        new("GET", InboundReceiptPartnerMaterials),
        new("GET", InboundReceiptRecentSuppliers),
        new("POST", InboundReceiptLatestPrices),
        new("GET", InboundReceiptPriceHistory),
        new("GET", InboundReceiptSummary),

        // 出库业务
        new("GET", OutboundPage),
        new("GET", OutboundPage2),
        new("GET", OutboundMaterials),
        new("GET", OutboundCustomerMaterials),
        new("GET", OutboundRecentCustomers),
        new("POST", OutboundDispatch),
        new("PATCH", OutboundDispatch),
        new("PATCH", OutboundReceipt),
        new("POST", OutboundFastDeparture),
        new("POST", OutboundFinanceApprove),
        new("POST", OutboundFinanceReject),
        new("PATCH", OutboundRevise),
        new("PATCH", OutboundCorrect),
        new("PATCH", OutboundLock),
        new("GET", OutboundRemovePreview),
        new("DELETE", OutboundRemove),
        new("GET", OutboundSummary),

        // 图片与附件
        new("GET", ImagesUpload),
        new("POST", ImagesUpload),
        new("DELETE", ImagesUpload),
    ];
}
