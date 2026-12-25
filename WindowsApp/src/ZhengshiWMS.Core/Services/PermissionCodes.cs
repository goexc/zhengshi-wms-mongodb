namespace ZhengshiWMS.Core.Services;

/// <summary>
/// 与后端 Ensure*Catalog 及 Web 端完全对齐的菜单与按钮权限标识常量。
/// </summary>
public static class PermissionCodes
{
    // 菜单权限
    public const string MenuHome = "home";
    public const string MenuOutboundOrder = "outbound:order";
    public const string MenuOutboundReport = "outbound:report";
    public const string MenuInboundReceipt = "inbound:receipt";
    public const string MenuInboundReport = "inbound:report";
    public const string MenuPlan = "plan";
    public const string MenuMaterialList = "material:list";
    public const string MenuMaterialQuote = "material:quote";
    public const string MenuPartnerCustomer = "business_partner:customer";
    public const string MenuPartnerSupplier = "business_partner:supplier";
    public const string MenuPartnerCarrier = "business_partner:carrier";
    public const string MenuFinanceAcceptance = "finance:acceptance";
    public const string MenuFinanceInvoice = "finance:invoice";
    public const string MenuFinanceSupplierInvoice = "finance:supplier-invoice";
    public const string MenuFinanceInvoiceReconciliation = "finance:invoice-reconciliation";
    public const string MenuImage = "image";

    // 出库单按钮权限
    public const string OutboundList = "outbound:order:list";
    public const string OutboundDispatch = "outbound:order:dispatch";
    public const string OutboundAdd = "outbound:order:add";
    public const string OutboundReceipt = "outbound:order:receipt";
    public const string OutboundFinanceApprove = "outbound:order:finance_approve";
    public const string OutboundPriceView = "outbound:price:view";
    public const string OutboundRevise = "outbound:order:revise";
    public const string OutboundFast = "outbound:order:fast";
    public const string OutboundDelete = "outbound:order:delete";

    // 入库单按钮权限
    public const string InboundList = "inbound:receipt:list";
    public const string InboundAdd = "inbound:receipt:add";
    public const string InboundEdit = "inbound:receipt:edit";
    public const string InboundFinanceApprove = "inbound:receipt:finance_approve";
    public const string InboundPriceView = "inbound:price:view";
    public const string InboundRevise = "inbound:receipt:revise";
    public const string InboundFast = "inbound:receipt:fast";
    public const string InboundRecord = "inbound:receipt:record";
    public const string InboundDelete = "inbound:receipt:delete";

    // 计划按钮权限
    public const string PlanList = "plan:list";
    public const string PlanAdd = "plan:add";
    public const string PlanEdit = "plan:edit";
    public const string PlanStatus = "plan:status";
    public const string PlanDelete = "plan:delete";

    // 物料按钮权限
    public const string MaterialEdit = "material:material:edit";
    public const string MaterialDelete = "material:material:delete";

    // 合作伙伴按钮权限
    public const string CustomerList = "business_partner:customer:list";
    public const string CustomerStatus = "business_partner:customer:status";
    public const string CustomerEdit = "business_partner:customer:edit";
    public const string CustomerDelete = "business_partner:customer:delete";

    public const string SupplierList = "business_partner:supplier:list";
    public const string SupplierTransaction = "business_partner:supplier:transaction";
    public const string SupplierStatus = "business_partner:supplier:status";
    public const string SupplierEdit = "business_partner:supplier:edit";
    public const string SupplierDelete = "business_partner:supplier:delete";

    public const string CarrierList = "business_partner:carrier:list";
    public const string CarrierAdd = "business_partner:carrier:add";
    public const string CarrierTransaction = "business_partner:carrier:transaction";
    public const string CarrierStatus = "business_partner:carrier:status";
    public const string CarrierEdit = "business_partner:carrier:edit";
    public const string CarrierDelete = "business_partner:carrier:delete";

    // 客户财务按钮权限
    public const string FinanceAcceptanceList = "finance:acceptance:list";
    public const string FinanceAcceptanceAdd = "finance:acceptance:add";
    public const string FinanceAcceptanceEdit = "finance:acceptance:edit";
    public const string FinanceAcceptanceRedeem = "finance:acceptance:redeem";
    public const string FinanceAcceptanceReverse = "finance:acceptance:reverse";
    public const string FinanceAcceptanceVoid = "finance:acceptance:void";

    public const string FinanceInvoiceList = "finance:invoice:list";
    public const string FinanceInvoiceAdd = "finance:invoice:add";
    public const string FinanceInvoiceEdit = "finance:invoice:edit";
    public const string FinanceInvoiceVoid = "finance:invoice:void";

    public const string FinanceSupplierInvoiceList = "finance:supplier_invoice:list";
    public const string FinanceSupplierInvoiceAdd = "finance:supplier_invoice:add";
    public const string FinanceSupplierInvoiceEdit = "finance:supplier_invoice:edit";
    public const string FinanceSupplierInvoiceVoid = "finance:supplier_invoice:void";

    public const string FinanceReconciliationList = "finance:reconciliation:list";
    public const string FinanceReconciliationOpening = "finance:reconciliation:opening";

    // 权限管理与系统配置（Phase 6：兼容旧 privilege:* 与新 acl:* 两套按钮权限前缀）
    public const string MenuAclOperatingEntity = "acl:operating_entity";
    public const string MenuAclAppVersion = "acl:app_version";

    public const string PrivilegeRoleList = "privilege:role:list";
    public const string PrivilegeRoleDelete = "privilege:role:delete";

    public const string PrivilegeMenuList = "privilege:menu:list";
    public const string PrivilegeMenuAdd = "privilege:menu:add";
    public const string PrivilegeMenuEdit = "privilege:menu:edit";
    public const string PrivilegeMenuDelete = "privilege:menu:delete";

    public const string PrivilegeApiAdd = "privilege:api:add";
    public const string PrivilegeApiEdit = "privilege:api:edit";
    public const string PrivilegeApiDelete = "privilege:api:delete";

    public const string PrivilegeDepartmentAdd = "privilege:department:add";
    public const string PrivilegeDepartmentEdit = "privilege:department:edit";
    public const string PrivilegeDepartmentDelete = "privilege:department:delete";

    public const string AclOperatingEntityList = "acl:operating_entity:list";
    public const string AclOperatingEntityAdd = "acl:operating_entity:add";
    public const string AclOperatingEntityEdit = "acl:operating_entity:edit";
    public const string AclOperatingEntityStatus = "acl:operating_entity:status";
    public const string AclOperatingEntityDefault = "acl:operating_entity:default";
    public const string AclOperatingEntityDelete = "acl:operating_entity:delete";

    public const string AclAppVersionList = "acl:app_version:list";
    public const string AclAppVersionAdd = "acl:app_version:add";
    public const string AclAppVersionEdit = "acl:app_version:edit";
    public const string AclAppVersionStatus = "acl:app_version:status";
    public const string AclAppVersionDelete = "acl:app_version:delete";
}
