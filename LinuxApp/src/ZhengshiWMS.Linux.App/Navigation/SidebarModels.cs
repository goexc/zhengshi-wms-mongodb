using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Linux.App.Navigation;

public sealed partial class SidebarNavItemVm : ObservableObject
{
    public string RoutePath { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string GroupTitle { get; init; } = string.Empty;
    public string BadgeText { get; init; } = string.Empty;
    public string IconGlyph { get; init; } = "■";
    public bool IsGroup { get; init; }
    public bool IsImplemented { get; init; } = true;
    public ObservableCollection<SidebarNavItemVm> Children { get; } = [];

    [ObservableProperty] private bool _isExpanded = true;
    [ObservableProperty] private bool _isActive;

    public bool HasBadge => !string.IsNullOrWhiteSpace(BadgeText);
    public string ChevronText => IsExpanded ? "▾" : "▸";

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ChevronText));

    public static string MapIconGlyph(string? routePath)
    {
        var path = MenuNormalizer.NormalizeRoutePath(routePath);
        return path switch
        {
            RoutePaths.Home => "⌂",
            "/outbound" or RoutePaths.OutboundReceipt => "▤",
            RoutePaths.OutboundDispatch => "＋",
            RoutePaths.OutboundFastReceipt => "✓",
            RoutePaths.OutboundReport or RoutePaths.InboundReport => "▥",
            "/inbound" or RoutePaths.InboundReceipt => "⬇",
            RoutePaths.Plan => "◷",
            "/material" or RoutePaths.MaterialList => "◫",
            RoutePaths.MaterialQuote => "¥",
            "/business_partner" or RoutePaths.PartnerCustomer or RoutePaths.PartnerSupplier or RoutePaths.PartnerCarrier => "◎",
            "/finance" or RoutePaths.FinanceAcceptance or RoutePaths.FinanceInvoice or RoutePaths.FinanceSupplierInvoice or RoutePaths.FinanceInvoiceReconciliation => "◈",
            RoutePaths.ImageLibrary => "◩",
            _ when path.StartsWith("/acl", StringComparison.OrdinalIgnoreCase) => "⚙",
            _ => "▪"
        };
    }

    public static List<SidebarNavItemVm> BuildSidebarTree(
        IReadOnlyList<MenuNode> normalizedMenus,
        bool ensureOutboundEntry,
        Func<string, bool> isImplementedChecker)
    {
        var items = new List<SidebarNavItemVm>();
        var addedRoutes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddLeaf(MenuNode node, string groupTitle, List<SidebarNavItemVm> target)
        {
            var route = ResolveMenuRoute(node);
            if (string.IsNullOrEmpty(route) || !addedRoutes.Add(route)) return;
            var desc = HomeWorkspaceHelper.FindModule(route);
            var title = !string.IsNullOrWhiteSpace(node.Meta?.Title)
                ? node.Meta.Title.Trim()
                : (desc?.Title ?? route);
            var implemented = isImplementedChecker(route);
            var badge = implemented ? string.Empty : "规划中";

            target.Add(new SidebarNavItemVm
            {
                RoutePath = route,
                Title = title,
                GroupTitle = string.IsNullOrWhiteSpace(groupTitle) ? title : groupTitle,
                IsGroup = false,
                IsImplemented = implemented,
                BadgeText = badge,
                IconGlyph = MapIconGlyph(route)
            });
        }

        var hasHome = MenuNormalizer.GetFlatMenuList(normalizedMenus)
            .Any(m => !(m.Meta?.Hidden ?? false) && string.Equals(ResolveMenuRoute(m), RoutePaths.Home, StringComparison.OrdinalIgnoreCase));
        if (!hasHome)
        {
            addedRoutes.Add(RoutePaths.Home);
            items.Add(new SidebarNavItemVm
            {
                RoutePath = RoutePaths.Home,
                Title = "首页工作台",
                GroupTitle = "首页",
                IsGroup = false,
                IsImplemented = true,
                IconGlyph = MapIconGlyph(RoutePaths.Home)
            });
        }

        foreach (var root in normalizedMenus)
        {
            if (root is null || (root.Meta?.Hidden ?? false)) continue;
            var visibleChildren = MenuNormalizer.GetVisibleChildren(root);
            var rootTitle = !string.IsNullOrWhiteSpace(root.Meta?.Title) ? root.Meta.Title.Trim() : MenuNormalizer.GetNavigationTitle(root);

            if (visibleChildren.Count == 0)
            {
                AddLeaf(root, rootTitle, items);
                continue;
            }

            if (visibleChildren.Count == 1 && MenuNormalizer.GetVisibleChildren(visibleChildren[0]).Count == 0)
            {
                AddLeaf(visibleChildren[0], rootTitle, items);
                continue;
            }

            var childVms = new List<SidebarNavItemVm>();
            foreach (var child in visibleChildren)
            {
                var grandChildren = MenuNormalizer.GetVisibleChildren(child);
                if (grandChildren.Count > 0)
                {
                    foreach (var gc in grandChildren)
                    {
                        AddLeaf(gc, rootTitle, childVms);
                    }
                }
                else
                {
                    AddLeaf(child, rootTitle, childVms);
                }
            }

            if (childVms.Count == 0) continue;
            if (childVms.Count == 1)
            {
                items.Add(childVms[0]);
                continue;
            }

            var rootPath = MenuNormalizer.NormalizeRoutePath(root.Path);
            var isCoreExpanded = rootPath.StartsWith("/outbound", StringComparison.OrdinalIgnoreCase)
                                 || !rootPath.StartsWith("/acl", StringComparison.OrdinalIgnoreCase);
            var groupVm = new SidebarNavItemVm
            {
                RoutePath = rootPath,
                Title = rootTitle,
                GroupTitle = rootTitle,
                IsGroup = true,
                IsExpanded = isCoreExpanded,
                IsImplemented = childVms.Any(c => c.IsImplemented),
                IconGlyph = MapIconGlyph(rootPath)
            };
            foreach (var c in childVms)
            {
                groupVm.Children.Add(c);
            }
            items.Add(groupVm);
        }

        if (ensureOutboundEntry && !addedRoutes.Contains(RoutePaths.OutboundReceipt))
        {
            addedRoutes.Add(RoutePaths.OutboundReceipt);
            items.Insert(Math.Min(1, items.Count), new SidebarNavItemVm
            {
                RoutePath = RoutePaths.OutboundReceipt,
                Title = "出库单管理",
                GroupTitle = "出库管理",
                IsGroup = false,
                IsImplemented = true,
                IconGlyph = MapIconGlyph(RoutePaths.OutboundReceipt)
            });
        }

        return items;
    }

    public static string ResolveMenuRoute(MenuNode node)
    {
        var path = MenuNormalizer.NormalizeRoutePath(node.Path);
        if (!string.IsNullOrEmpty(path)) return path;
        var comp = MenuNormalizer.NormalizeMenuComponentPath(node.Component);
        return MenuNormalizer.NormalizeRoutePath(comp);
    }
}
