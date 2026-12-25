using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Services;

public sealed record BeijingGreetingInfo(string Greeting, string DateLabel, string WeekdayLabel);

public sealed record QuickLedgerEntry(
    string Path,
    string Title,
    string Description,
    string Badge,
    string Tone,
    bool IsImplemented,
    string PhaseLabel);

public sealed record ModuleDescriptor(
    string RoutePath,
    string Title,
    string GroupTitle,
    string Description,
    string PhaseLabel,
    bool IsImplemented,
    string IconKey);

/// <summary>
/// 首页工作台问候、常用账簿卡片生成及全模块目录元数据（与 web/src/views/home/homeHelpers.ts 对齐）。
/// </summary>
public static class HomeWorkspaceHelper
{
    private static readonly string[] WeekdayNames =
        ["星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"];

    public static readonly IReadOnlyList<ModuleDescriptor> AllModules =
    [
        new("/home", "首页", "首页", "仓库高频作业与常用账簿直达工作台", "Phase 1 · 已就绪", true, "Home"),
        new("/outbound/receipt", "出库单管理", "出库管理", "扫码查单、现场签收、A5 送货单打印与财务核价", "Phase 1 · 已就绪", true, "Outbound"),
        new("/outbound/dispatch", "极速开单", "出库管理", "三步开具无价送货单并直连 A5 激光打印", "Phase 1 · 已就绪", true, "Dispatch"),
        new("/outbound/fast-receipt", "极速签收", "出库管理", "手写纸单一步带价补录与自动回读核验", "Phase 1 · 已就绪", true, "FastReceipt"),
        new("/outbound/report", "出库报表", "出库管理", "客户对账汇总、Excel 导出与 A4 横向打印", "Phase 2 · 已就绪", true, "Report"),
        new("/inbound/receipt", "入库单管理", "入库管理", "仓库一步无价入库、财务带价录单与左图右表核价", "Phase 3 · 已就绪", true, "Inbound"),
        new("/inbound/report", "入库报表", "入库管理", "采购/外协与退货对账汇总、入开票池统计", "Phase 3 · 已就绪", true, "Report"),
        new("/business_partner/customer", "客户管理", "合作伙伴", "客户档案、应收/贷项余额与往来财务流水", "Phase 4 · 已就绪", true, "Customer"),
        new("/business_partner/supplier", "供应商管理", "合作伙伴", "供应商档案、应付/预付余额与结款流水", "Phase 4 · 已就绪", true, "Supplier"),
        new("/business_partner/carrier", "承运商管理", "合作伙伴", "承运商档案、应付运费与结算流水", "Phase 4 · 已就绪", true, "Carrier"),
        new("/finance/acceptance", "客户承兑", "客户财务", "承兑汇票登记、到期提醒与确认到账核销", "Phase 4 · 已就绪", true, "Finance"),
        new("/finance/invoice", "销售开票记录", "客户财务", "销项发票登记、税额试算与出库单关联锁定", "Phase 4 · 已就绪", true, "Invoice"),
        new("/finance/supplier-invoice", "进项发票记录", "客户财务", "供应商进项发票台账与入库单关联锁定", "Phase 4 · 已就绪", true, "Invoice"),
        new("/finance/invoice-reconciliation", "发票差额对账", "客户财务", "进销项实时差额、按月时间轴与对账关账锁", "Phase 4 · 已就绪", true, "Reconcile"),
        new("/material/list", "物料管理", "物料管理", "物料档案、工艺属性与客户历史单价管理", "Phase 5 · 已就绪", true, "Material"),
        new("/material/quote", "客户新增物料报价", "物料管理", "首次交付追踪、多分组成本分解核算与转定价", "Phase 5 · 已就绪", true, "Quote"),
        new("/plan", "计划管理", "计划管理", "采购与生产执行计划跟踪与状态流转", "Phase 5 · 已就绪", true, "Plan"),
        new("/image", "素材管理", "素材管理", "线上图库检索、大图预览与 OSS 链接复制", "Phase 5 · 已就绪", true, "Media"),
        new("/acl/user", "用户管理", "权限管理", "账号档案、部门归属、角色分配与密码重置", "Phase 6 · 已就绪", true, "Acl"),
        new("/acl/role", "角色管理", "权限管理", "角色权限、三态菜单树与 API 策略分配", "Phase 6 · 已就绪", true, "Acl"),
        new("/acl/menu", "菜单管理", "权限管理", "多级菜单与按钮权限树维护", "Phase 6 · 已就绪", true, "Acl"),
        new("/acl/api", "接口管理", "权限管理", "分组树形后端 API 权限目录维护", "Phase 6 · 已就绪", true, "Acl"),
        new("/acl/department", "部门管理", "权限管理", "多级组织部门树维护与排序", "Phase 6 · 已就绪", true, "Acl"),
        new("/acl/operating_entity", "经营主体", "权限管理", "多经营主体档案、税务属性与默认主体配置", "Phase 6 · 已就绪", true, "Acl"),
        new("/acl/app_version", "移动端版本管理", "权限管理", "Android/Windows 安装包流式上传发布与扫码下载", "Phase 6 · 已就绪", true, "Acl"),
    ];

    private sealed record QuickEntryTemplate(
        string[] MatchPaths,
        string[] MatchComponents,
        string FallbackTitle,
        string Description,
        string Badge,
        string Tone,
        bool IsImplemented,
        string PhaseLabel);

    private static readonly QuickEntryTemplate[] QuickEntryTemplates =
    [
        new(["/outbound/receipt"], ["/outbound/receipt/index", "/outbound/receipt/index2"], "出库单管理", "扫码查单 · 签收打印与核价", "黄联凭证", "voucher", true, "已就绪"),
        new(["/inbound/receipt"], ["/inbound/receipt/index"], "入库单管理", "一步录单 · 入库核价归档", "黄联凭证", "voucher", true, "已就绪"),
        new(["/outbound/report"], ["/outbound/report/index"], "出库报表", "客户对账汇总 · Excel/A4打印", "对账报表", "voucher", true, "已就绪"),
        new(["/inbound/report"], ["/inbound/report/index"], "入库报表", "供货对账汇总 · 进项票池", "对账报表", "voucher", true, "已就绪"),
        new(["/finance/invoice-reconciliation"], ["/finance/invoice-reconciliation/index"], "发票差额对账", "进销项实时差额与月度流水", "财务核算", "finance", true, "已就绪"),
        new(["/finance/invoice"], ["/finance/invoice/index"], "销售开票记录", "客户销项发票凭证留档", "财务台账", "finance", true, "已就绪"),
        new(["/finance/supplier-invoice"], ["/finance/supplier-invoice/index"], "进项发票记录", "采购进项发票登记与核查", "财务台账", "finance", true, "已就绪"),
        new(["/finance/acceptance"], ["/finance/acceptance/index"], "客户承兑", "承兑汇票到期提醒与到账核销", "财务台账", "finance", true, "已就绪"),
        new(["/material/quote"], ["/material/quote/index"], "客户新增物料报价", "首次交付成本核算与报价导出", "报价核算", "ops", true, "已就绪"),
        new(["/business_partner/customer"], ["/business_partner/customer/index"], "客户管理", "客户档案、应收账款与流水", "往来档案", "partner", true, "已就绪"),
        new(["/business_partner/supplier"], ["/business_partner/supplier/index"], "供应商管理", "供应商档案、应付余额与结款", "往来档案", "partner", true, "已就绪"),
        new(["/plan"], ["/plan/index"], "计划管理", "采购与生产执行计划跟踪", "业务计划", "ops", true, "已就绪"),
    ];

    public static ModuleDescriptor? FindModule(string? routePath)
    {
        var normalized = MenuNormalizer.NormalizeRoutePath(routePath);
        if (string.IsNullOrEmpty(normalized)) return null;
        return AllModules.FirstOrDefault(m => string.Equals(m.RoutePath, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static BeijingGreetingInfo GetBeijingGreeting(DateTimeOffset? now = null)
    {
        var beijing = TimeZoneInfo.ConvertTime(now ?? DateTimeOffset.UtcNow, BeijingTime.Zone);
        var hour = beijing.Hour;
        var greeting = hour switch
        {
            >= 5 and < 12 => "上午好",
            >= 12 and < 14 => "中午好",
            >= 14 and < 18 => "下午好",
            >= 18 => "晚上好",
            _ => "夜深了"
        };
        var dateLabel = $"{beijing.Year}年{beijing.Month:00}月{beijing.Day:00}日";
        var weekday = WeekdayNames[(int)beijing.DayOfWeek];
        return new BeijingGreetingInfo(greeting, dateLabel, weekday);
    }

    public static string GetAvatarMonogram(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        return string.IsNullOrEmpty(trimmed) ? "仓" : trimmed[..1].ToUpperInvariant();
    }

    public static List<QuickLedgerEntry> CollectQuickEntries(IEnumerable<MenuNode>? preparedMenus, int limit = 8)
    {
        var flatLeaves = new List<MenuNode>();
        void CollectLeaves(IEnumerable<MenuNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node is null || (node.Meta?.Hidden ?? false)) continue;
                var visibleChildren = MenuNormalizer.GetVisibleChildren(node);
                if (visibleChildren.Count > 0)
                {
                    CollectLeaves(visibleChildren);
                }
                else if (!string.IsNullOrWhiteSpace(node.Path))
                {
                    flatLeaves.Add(node);
                }
            }
        }
        if (preparedMenus is not null)
        {
            CollectLeaves(preparedMenus);
        }

        var results = new List<QuickLedgerEntry>();
        var usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var tpl in QuickEntryTemplates)
        {
            if (results.Count >= limit) break;
            var matched = flatLeaves.FirstOrDefault(m =>
            {
                var p = MenuNormalizer.NormalizeRoutePath(m.Path);
                var c = MenuNormalizer.NormalizeMenuComponentPath(m.Component);
                return tpl.MatchPaths.Contains(p, StringComparer.OrdinalIgnoreCase)
                       || tpl.MatchComponents.Contains(c, StringComparer.OrdinalIgnoreCase);
            });
            if (matched is null) continue;

            var resolvedPath = MenuNormalizer.NormalizeRoutePath(matched.Path);
            if (string.IsNullOrEmpty(resolvedPath) || !usedPaths.Add(resolvedPath)) continue;

            var title = !string.IsNullOrWhiteSpace(matched.Meta?.Title)
                ? matched.Meta.Title.Trim()
                : tpl.FallbackTitle;

            results.Add(new QuickLedgerEntry(
                resolvedPath,
                title,
                tpl.Description,
                tpl.Badge,
                tpl.Tone,
                tpl.IsImplemented,
                tpl.PhaseLabel));
        }

        return results;
    }
}
