using System.Text.RegularExpressions;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Core.Services;

/// <summary>
/// 与 web/src/utils/menu.ts 完全对齐的动态菜单清洗、兜底标题与排序规则。
/// </summary>
public static partial class MenuNormalizer
{
    public static readonly IReadOnlyDictionary<string, string> PageTitles =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["/home"] = "首页",
            ["/login"] = "登录",
            ["/acl"] = "权限管理",
            ["/acl/menu"] = "菜单管理",
            ["/acl/api"] = "接口管理",
            ["/acl/department"] = "部门管理",
            ["/acl/role"] = "角色管理",
            ["/acl/user"] = "用户管理",
            ["/acl/operating_entity"] = "经营主体",
            ["/acl/app_version"] = "移动端版本管理",
            ["/business_partner"] = "合作伙伴",
            ["/business_partner/customer"] = "客户管理",
            ["/business_partner/supplier"] = "供应商管理",
            ["/business_partner/carrier"] = "承运商管理",
            ["/finance"] = "客户财务",
            ["/finance/acceptance"] = "客户承兑",
            ["/finance/invoice"] = "销售开票记录",
            ["/finance/supplier-invoice"] = "进项发票记录",
            ["/finance/invoice-reconciliation"] = "发票差额对账",
            ["/material"] = "物料管理",
            ["/material/list"] = "物料管理",
            ["/material/quote"] = "客户新增物料报价",
            ["/inbound"] = "入库管理",
            ["/inbound/receipt"] = "入库单管理",
            ["/inbound/report"] = "入库报表",
            ["/outbound"] = "出库管理",
            ["/outbound/receipt"] = "出库单管理",
            ["/outbound/report"] = "出库报表",
            ["/plan"] = "计划管理",
            ["/image"] = "素材管理",
        };

    private static readonly IReadOnlyDictionary<string, string> LegacyComponentAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["/outbound/receipt/index2"] = "/outbound/receipt/index",
        };

    private static readonly HashSet<string> RetiredAccountCenterLabels =
        new(StringComparer.Ordinal) { "账户中心", "账号中心", "个人中心" };

    [GeneratedRegex(@"[\u3400-\u9fff]")]
    private static partial Regex ChineseCharRegex();

    [GeneratedRegex(@"^/(?:supplier|warehouse(?:_(?:zone|rack|bin))?|inventory|product|screen|material/category|account(?:[-_]?center)?|acl/account|profile|personal|user[-_]?center)(?:/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex RetiredModulePathRegex();

    [GeneratedRegex(@"^/?(?:src/views/)?(?:supplier|warehouse(?:_(?:zone|rack|bin))?|inventory|product|screen|material/category|account(?:[-_]?center)?|acl/account|profile|personal|user[-_]?center)(?:/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex RetiredModuleComponentRegex();

    [GeneratedRegex(@"^(?:material:category|account(?:[-_]?center)?|profile|personal|user[-_]?center)(?::|$)", RegexOptions.IgnoreCase)]
    private static partial Regex RetiredAccountCenterPermsRegex();

    [GeneratedRegex(@"^(?:account(?:[-_]?center)?|profile|personal(?:[-_]?center)?|user[-_]?center)$", RegexOptions.IgnoreCase)]
    private static partial Regex RetiredAccountCenterNameRegex();

    [GeneratedRegex(@"^/outbound/(?:fast|order|receipt[-_]?2|order[-_]?2)(?:/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex RetiredOutboundPathRegex();

    [GeneratedRegex(@"^/?(?:src/views/)?outbound/(?:fast|order)(?:/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex RetiredOutboundComponentRegex();

    [GeneratedRegex(@"^Outbound_?receipt2$", RegexOptions.IgnoreCase)]
    private static partial Regex DuplicateReceiptNameRegex();

    [GeneratedRegex(@"^/?src/views/", RegexOptions.IgnoreCase)]
    private static partial Regex ViewsPrefixRegex();

    [GeneratedRegex(@"\.vue$", RegexOptions.IgnoreCase)]
    private static partial Regex VueExtRegex();

    [GeneratedRegex(@"/index2?$", RegexOptions.IgnoreCase)]
    private static partial Regex IndexSuffixRegex();

    public static string NormalizeRoutePath(string? value)
    {
        var text = (value ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text)) return string.Empty;
        text = ViewsPrefixRegex().Replace(text, string.Empty);
        text = VueExtRegex().Replace(text, string.Empty);
        text = IndexSuffixRegex().Replace(text, string.Empty);
        var trimmed = text.Trim('/');
        return string.IsNullOrEmpty(trimmed) ? string.Empty : "/" + trimmed;
    }

    public static string NormalizeMenuComponentPath(string? component)
    {
        var text = (component ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text)) return string.Empty;
        text = ViewsPrefixRegex().Replace(text, "/");
        text = VueExtRegex().Replace(text, string.Empty);
        text = text.TrimEnd('/');
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var normalized = text.StartsWith('/') ? text : "/" + text;
        return LegacyComponentAliases.TryGetValue(normalized, out var mapped) ? mapped : normalized;
    }

    public static string GetNavigationTitle(MenuNode item)
    {
        var title = (item.Meta?.Title ?? string.Empty).Trim();
        var name = (item.Name ?? string.Empty).Trim();
        if (ChineseCharRegex().IsMatch(title)) return title;
        if (ChineseCharRegex().IsMatch(name)) return name;

        var pathKey = NormalizeRoutePath(item.Path);
        if (!string.IsNullOrEmpty(pathKey) && PageTitles.TryGetValue(pathKey, out var fromPath))
        {
            return fromPath;
        }
        var compKey = NormalizeRoutePath(item.Component);
        if (!string.IsNullOrEmpty(compKey) && PageTitles.TryGetValue(compKey, out var fromComp))
        {
            return fromComp;
        }
        return !string.IsNullOrEmpty(title) ? title : name;
    }

    public static List<MenuNode> PrepareNavigationMenus(IEnumerable<MenuNode>? menuList)
    {
        if (menuList is null) return [];
        var cleaned = FilterRetiredOutboundMenus(FilterRetiredMenus(menuList));
        return PrepareRecursive(cleaned);
    }

    public static List<MenuNode> FilterRetiredMenus(IEnumerable<MenuNode>? menuList)
    {
        if (menuList is null) return [];
        var list = new List<MenuNode>();
        foreach (var item in menuList)
        {
            if (item is null) continue;
            var path = (item.Path ?? string.Empty).Trim();
            var comp = (item.Component ?? string.Empty).Trim();
            if (RetiredModulePathRegex().IsMatch(path)
                || RetiredModuleComponentRegex().IsMatch(comp)
                || IsRetiredAccountCenter(item))
            {
                continue;
            }
            list.Add(CloneWithChildren(item, FilterRetiredMenus(item.Children)));
        }
        return list;
    }

    public static List<MenuNode> FilterRetiredOutboundMenus(IEnumerable<MenuNode>? menuList)
    {
        if (menuList is null) return [];
        var filtered = new List<MenuNode>();
        foreach (var item in menuList)
        {
            if (item is null) continue;
            var path = (item.Path ?? string.Empty).Trim();
            var comp = (item.Component ?? string.Empty).Trim();
            if (RetiredOutboundPathRegex().IsMatch(path)
                || RetiredOutboundComponentRegex().IsMatch(comp)
                || IsDuplicateReceiptLabel(item))
            {
                continue;
            }
            filtered.Add(CloneWithChildren(item, FilterRetiredOutboundMenus(item.Children)));
        }

        // 同级若存在多个指向出库单页的重复菜单，仅保留规范路径 /outbound/receipt（或首项）
        var receiptMenus = filtered.Where(IsCanonicalReceiptTarget).ToList();
        if (receiptMenus.Count <= 1)
        {
            return filtered;
        }

        var preferred = receiptMenus.FirstOrDefault(m =>
            string.Equals((m.Path ?? string.Empty).Trim(), "/outbound/receipt", StringComparison.OrdinalIgnoreCase))
            ?? receiptMenus[0];

        return filtered.Where(m => !IsCanonicalReceiptTarget(m) || ReferenceEquals(m, preferred)).ToList();
    }

    public static List<MenuNode> GetVisibleChildren(MenuNode node)
        => (node.Children ?? []).Where(c => c is not null && !(c.Meta?.Hidden ?? false)).ToList();

    public static List<MenuNode> GetFlatMenuList(IEnumerable<MenuNode>? menuList)
    {
        var result = new List<MenuNode>();
        if (menuList is null) return result;
        void Walk(IEnumerable<MenuNode> items)
        {
            foreach (var item in items)
            {
                if (item is null) continue;
                result.Add(item);
                if (item.Children is { Count: > 0 })
                {
                    Walk(item.Children);
                }
            }
        }
        Walk(menuList);
        return result;
    }

    private static List<MenuNode> PrepareRecursive(List<MenuNode> items)
    {
        var prepared = items
            .Select(item =>
            {
                var cloned = CloneWithChildren(item, PrepareRecursive(item.Children ?? []));
                cloned.Meta.Title = GetNavigationTitle(cloned);
                return cloned;
            })
            .OrderBy(i => i.SortId)
            .ToList();

        static bool IsGroup(MenuNode node, string groupPath)
            => !(node.Meta?.Hidden ?? false)
               && (string.Equals(NormalizeRoutePath(node.Path), groupPath, StringComparison.OrdinalIgnoreCase)
                   || string.Equals((node.Meta?.Perms ?? string.Empty).Trim(), groupPath.TrimStart('/'), StringComparison.OrdinalIgnoreCase));

        var financeIndex = prepared.FindIndex(item => IsGroup(item, "/finance"));
        if (financeIndex >= 0 && prepared.Any(item => IsGroup(item, "/business_partner")))
        {
            var finance = prepared[financeIndex];
            prepared.RemoveAt(financeIndex);
            var partnerIndex = prepared.FindIndex(item => IsGroup(item, "/business_partner"));
            prepared.Insert(partnerIndex + 1, finance);
        }

        return prepared;
    }

    private static bool IsRetiredAccountCenter(MenuNode item)
    {
        var title = (item.Meta?.Title ?? string.Empty).Trim();
        var name = (item.Name ?? string.Empty).Trim();
        var perms = (item.Meta?.Perms ?? string.Empty).Trim();
        return RetiredAccountCenterLabels.Contains(title)
               || RetiredAccountCenterLabels.Contains(name)
               || RetiredAccountCenterNameRegex().IsMatch(name)
               || RetiredAccountCenterPermsRegex().IsMatch(perms);
    }

    private static bool IsDuplicateReceiptLabel(MenuNode item)
    {
        var title = (item.Meta?.Title ?? string.Empty).Trim();
        var name = (item.Name ?? string.Empty).Trim();
        return string.Equals(title, "出库单2", StringComparison.Ordinal)
               || string.Equals(name, "出库单2", StringComparison.Ordinal)
               || DuplicateReceiptNameRegex().IsMatch(name);
    }

    private static bool IsCanonicalReceiptTarget(MenuNode item)
        => string.Equals(NormalizeMenuComponentPath(item.Component), "/outbound/receipt/index", StringComparison.OrdinalIgnoreCase);

    private static MenuNode CloneWithChildren(MenuNode source, List<MenuNode> children)
    {
        var meta = source.Meta ?? new MenuMeta();
        return new MenuNode
        {
            Id = source.Id,
            Type = source.Type,
            SortId = source.SortId,
            ParentId = source.ParentId,
            Path = source.Path,
            Name = source.Name,
            Component = source.Component,
            Remark = source.Remark,
            Meta = new MenuMeta
            {
                Title = meta.Title,
                Icon = meta.Icon,
                Transition = meta.Transition,
                Hidden = meta.Hidden,
                Fixed = meta.Fixed,
                IsFull = meta.IsFull,
                Perms = meta.Perms
            },
            Children = children
        };
    }
}
