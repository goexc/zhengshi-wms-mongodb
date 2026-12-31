namespace ZhengshiWMS.Linux.App.Navigation;

public static class RoutePaths
{
    public const string Home = "/home";

    // 出库管理（Phase 1 已实现前 3 项）
    public const string OutboundReceipt = "/outbound/receipt";
    public const string OutboundDispatch = "/outbound/dispatch";
    public const string OutboundFastReceipt = "/outbound/fast-receipt";
    public const string OutboundReport = "/outbound/report";

    // 入库管理（Phase 2+）
    public const string InboundReceipt = "/inbound/receipt";
    public const string InboundReport = "/inbound/report";

    // 计划/物料/往来/财务/素材/权限（Phase 2+）
    public const string Plan = "/plan";
    public const string MaterialList = "/material/list";
    public const string MaterialQuote = "/material/quote";
    public const string PartnerCustomer = "/business_partner/customer";
    public const string PartnerSupplier = "/business_partner/supplier";
    public const string PartnerCarrier = "/business_partner/carrier";
    public const string FinanceAcceptance = "/finance/acceptance";
    public const string FinanceInvoice = "/finance/invoice";
    public const string FinanceSupplierInvoice = "/finance/supplier-invoice";
    public const string FinanceInvoiceReconciliation = "/finance/invoice-reconciliation";
    public const string ImageLibrary = "/image";
    public const string AclUser = "/acl/user";
    public const string AclRole = "/acl/role";
    public const string AclMenu = "/acl/menu";
    public const string AclApi = "/acl/api";
    public const string AclDepartment = "/acl/department";
    public const string AclOperatingEntity = "/acl/operating_entity";
    public const string AclAppVersion = "/acl/app_version";
}
