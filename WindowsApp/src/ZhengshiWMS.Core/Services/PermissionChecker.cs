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

    public static bool CanViewOutboundPrice(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, "outbound:price:view")
           || HasButton(buttons, "outbound:order:finance_approve")
           || HasButton(buttons, "outbound:order:revise")
           || HasButton(buttons, "outbound:order:fast");

    public static bool CanDispatchOutbound(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, "outbound:order:dispatch")
           || HasButton(buttons, "outbound:order:add")
           || HasButton(buttons, "outbound:order:list");

    public static bool CanReceiptOutbound(IEnumerable<ButtonPermission>? buttons)
        => HasButton(buttons, "outbound:order:receipt")
           || HasButton(buttons, "outbound:order:dispatch");

    public static bool CanEditUnsignedOutbound(IEnumerable<ButtonPermission>? buttons)
        => CanDispatchOutbound(buttons) || CanReceiptOutbound(buttons);

    public static bool CanFastOutbound(IEnumerable<ButtonPermission>? buttons)
        => CanViewOutboundPrice(buttons);
}
