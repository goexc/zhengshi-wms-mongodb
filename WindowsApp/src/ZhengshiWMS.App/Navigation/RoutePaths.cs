namespace ZhengshiWMS.App.Navigation;

/// <summary>
/// 与 Web 端路由 1:1 对应的桌面端路由路径常量（外加桌面端高频作业子路径）。
/// </summary>
public static class RoutePaths
{
    public const string Home = "/home";

    // 出库管理
    public const string OutboundReceipt = "/outbound/receipt";
    public const string OutboundDispatch = "/outbound/dispatch";
    public const string OutboundFastReceipt = "/outbound/fast-receipt";
    public const string OutboundReport = "/outbound/report";

    // 入库管理
    public const string InboundReceipt = "/inbound/receipt";
    public const string InboundReport = "/inbound/report";

    // 计划管理
    public const string Plan = "/plan";

    // 物料管理
    public const string MaterialList = "/material/list";
    public const string MaterialQuote = "/material/quote";

    // 合作伙伴
    public const string PartnerCustomer = "/business_partner/customer";
    public const string PartnerSupplier = "/business_partner/supplier";
    public const string PartnerCarrier = "/business_partner/carrier";

    // 客户财务
    public const string FinanceAcceptance = "/finance/acceptance";
    public const string FinanceInvoice = "/finance/invoice";
    public const string FinanceSupplierInvoice = "/finance/supplier-invoice";
    public const string FinanceInvoiceReconciliation = "/finance/invoice-reconciliation";

    // 素材管理
    public const string ImageLibrary = "/image";

    // 权限管理（Phase 6 后置）
    public const string AclUser = "/acl/user";
    public const string AclRole = "/acl/role";
    public const string AclMenu = "/acl/menu";
    public const string AclApi = "/acl/api";
    public const string AclDepartment = "/acl/department";
    public const string AclOperatingEntity = "/acl/operating_entity";
    public const string AclAppVersion = "/acl/app_version";
}
