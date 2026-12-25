using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Services;

public static class PermissionChecker
{
    public static bool HasButton(IEnumerable<ButtonPermission>? buttons, string perm)
    {
        if (buttons is null || string.IsNullOrWhiteSpace(perm))
        {
            return false;
        }
        var target = perm.Trim();
        return buttons.Any(b => string.Equals(b.Perms?.Trim(), target, StringComparison.Ordinal));
    }

    public static bool HasAnyButton(IEnumerable<ButtonPermission>? buttons, params string[] perms)
    {
        if (buttons is null || perms is null || perms.Length == 0)
        {
            return false;
        }
        var set = buttons
            .Select(b => b.Perms?.Trim())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToHashSet(StringComparer.Ordinal);
        return perms.Any(p => !string.IsNullOrWhiteSpace(p) && set.Contains(p.Trim()));
    }

    public static bool HasMenu(IEnumerable<MenuNode>? menus, string routePathOrPerm)
    {
        if (menus is null || string.IsNullOrWhiteSpace(routePathOrPerm))
        {
            return false;
        }
        var targetRaw = routePathOrPerm.Trim();
        var targetRoute = MenuNormalizer.NormalizeRoutePath(targetRaw);
        foreach (var node in MenuNormalizer.GetFlatMenuList(menus))
        {
            if (node.Meta?.Hidden ?? false) continue;
            if (!string.IsNullOrEmpty(targetRoute)
                && string.Equals(MenuNormalizer.NormalizeRoutePath(node.Path), targetRoute, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!string.IsNullOrWhiteSpace(node.Meta?.Perms)
                && string.Equals(node.Meta.Perms.Trim(), targetRaw, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    // ─── 出库权限（与 web/src/views/outbound/receipt/index.vue 与 homeHelpers.ts 严格对齐） ───

    public static bool CanViewOutboundPrice(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(
            buttons,
            PermissionCodes.OutboundPriceView,
            PermissionCodes.OutboundFinanceApprove,
            PermissionCodes.OutboundRevise,
            PermissionCodes.OutboundFast);

    public static bool CanDispatchOutbound(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(buttons, PermissionCodes.OutboundDispatch, PermissionCodes.OutboundAdd);

    public static bool CanReceiptOutbound(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(buttons, PermissionCodes.OutboundReceipt, PermissionCodes.OutboundDispatch);

    public static bool CanEditUnsignedOutbound(IEnumerable<ButtonPermission>? buttons)
        => CanDispatchOutbound(buttons) || CanReceiptOutbound(buttons);

    public static bool CanFastOutbound(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(
            buttons,
            PermissionCodes.OutboundFast,
            PermissionCodes.OutboundFinanceApprove,
            PermissionCodes.OutboundRevise);

    public static bool CanFinanceApproveOutbound(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(
            buttons,
            PermissionCodes.OutboundFinanceApprove,
            PermissionCodes.OutboundRevise);

    public static bool CanReviseOutbound(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(buttons, PermissionCodes.OutboundRevise, PermissionCodes.OutboundFinanceApprove);

    public static bool CanDeleteOutbound(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.OutboundDelete);

    // ─── 入库权限（与 web/src/views/inbound/receipt/index.vue 严格对齐） ───

    public static bool CanViewInboundPrice(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(
            buttons,
            PermissionCodes.InboundPriceView,
            PermissionCodes.InboundFinanceApprove,
            PermissionCodes.InboundRevise,
            PermissionCodes.InboundFast);

    public static bool CanAddInbound(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.InboundAdd);

    public static bool CanEditInbound(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(buttons, PermissionCodes.InboundEdit, PermissionCodes.InboundAdd);

    public static bool CanQuickInbound(IEnumerable<ButtonPermission>? buttons)
        => CanEditInbound(buttons);

    public static bool CanFastInbound(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(
            buttons,
            PermissionCodes.InboundFast,
            PermissionCodes.InboundFinanceApprove);

    public static bool CanFinanceApproveInbound(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(buttons, PermissionCodes.InboundFinanceApprove, PermissionCodes.InboundRevise);

    public static bool CanReviseOrCorrectInbound(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(buttons, PermissionCodes.InboundRevise, PermissionCodes.InboundFinanceApprove);

    public static bool CanLockInbound(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(buttons, PermissionCodes.InboundRevise, PermissionCodes.InboundFinanceApprove);

    public static bool CanDeleteInbound(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.InboundDelete);

    public static bool CanViewInboundRecord(IEnumerable<ButtonPermission>? buttons)
        => HasAnyButton(buttons, PermissionCodes.InboundRecord, PermissionCodes.InboundList);

    // ─── 合作伙伴权限（与 web/src/views/business_partner/* 严格对齐） ───

    public static bool CanViewCustomerList(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.CustomerList);

    public static bool CanEditCustomer(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.CustomerEdit);

    public static bool CanChangeCustomerStatus(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.CustomerStatus);

    public static bool CanDeleteCustomer(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.CustomerDelete);

    public static bool CanViewSupplierList(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.SupplierList);

    public static bool CanManageSupplierTransaction(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.SupplierTransaction);

    public static bool CanEditSupplier(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.SupplierEdit);

    public static bool CanChangeSupplierStatus(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.SupplierStatus);

    public static bool CanDeleteSupplier(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.SupplierDelete);

    public static bool CanViewCarrierList(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.CarrierList);

    public static bool CanAddCarrier(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.CarrierAdd);

    public static bool CanManageCarrierTransaction(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.CarrierTransaction);

    public static bool CanEditCarrier(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.CarrierEdit);

    public static bool CanChangeCarrierStatus(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.CarrierStatus);

    public static bool CanDeleteCarrier(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.CarrierDelete);

    // ─── 客户财务权限（与 api/internal/svc/finance_catalog.go 及 web/src/views/finance/* 严格对齐） ───

    public static bool CanViewFinanceAcceptance(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceAcceptanceList);

    public static bool CanAddFinanceAcceptance(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceAcceptanceAdd);

    public static bool CanEditFinanceAcceptance(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceAcceptanceEdit);

    public static bool CanRedeemFinanceAcceptance(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceAcceptanceRedeem);

    public static bool CanReverseFinanceAcceptance(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceAcceptanceReverse);

    public static bool CanVoidFinanceAcceptance(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceAcceptanceVoid);

    public static bool CanViewFinanceInvoice(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceInvoiceList);

    public static bool CanAddFinanceInvoice(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceInvoiceAdd);

    public static bool CanEditFinanceInvoice(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceInvoiceEdit);

    public static bool CanVoidFinanceInvoice(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceInvoiceVoid);

    public static bool CanViewSupplierInvoice(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceSupplierInvoiceList);

    public static bool CanAddSupplierInvoice(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceSupplierInvoiceAdd);

    public static bool CanEditSupplierInvoice(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceSupplierInvoiceEdit);

    public static bool CanVoidSupplierInvoice(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceSupplierInvoiceVoid);

    public static bool CanViewFinanceReconciliation(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceReconciliationList);

    public static bool CanEditFinanceReconciliationOpening(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.FinanceReconciliationOpening);

    // ─── 物料清单与计划权限（与 Web 端严格对齐） ───

    public static bool CanEditMaterial(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.MaterialEdit);

    public static bool CanDeleteMaterial(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.MaterialDelete);

    public static bool CanViewPlanList(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PlanList);

    public static bool CanAddPlan(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PlanAdd);

    public static bool CanEditPlan(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PlanEdit);

    public static bool CanChangePlanStatus(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PlanStatus);

    public static bool CanDeletePlan(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PlanDelete);

    // ─── 权限管理与系统配置（Phase 6） ───

    public static bool CanViewRoleList(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeRoleList);

    public static bool CanDeleteRole(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeRoleDelete);

    public static bool CanViewMenuList(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeMenuList);

    public static bool CanAddMenu(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeMenuAdd);

    public static bool CanEditMenu(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeMenuEdit);

    public static bool CanDeleteMenu(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeMenuDelete);

    public static bool CanAddApi(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeApiAdd);

    public static bool CanEditApi(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeApiEdit);

    public static bool CanDeleteApi(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeApiDelete);

    public static bool CanAddDepartment(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeDepartmentAdd);

    public static bool CanEditDepartment(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeDepartmentEdit);

    public static bool CanDeleteDepartment(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.PrivilegeDepartmentDelete);

    public static bool CanViewOperatingEntity(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclOperatingEntityList);

    public static bool CanAddOperatingEntity(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclOperatingEntityAdd);

    public static bool CanEditOperatingEntity(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclOperatingEntityEdit);

    public static bool CanChangeOperatingEntityStatus(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclOperatingEntityStatus);

    public static bool CanSetDefaultOperatingEntity(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclOperatingEntityDefault);

    public static bool CanDeleteOperatingEntity(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclOperatingEntityDelete);

    public static bool CanViewAppVersion(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclAppVersionList);

    public static bool CanAddAppVersion(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclAppVersionAdd);

    public static bool CanEditAppVersion(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclAppVersionEdit);

    public static bool CanChangeAppVersionStatus(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclAppVersionStatus);

    public static bool CanDeleteAppVersion(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, PermissionCodes.AclAppVersionDelete);
}
