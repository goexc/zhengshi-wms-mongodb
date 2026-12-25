using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Navigation;

public sealed partial class SidebarNavItemVm : ObservableObject
{
    public string RoutePath { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string GroupTitle { get; init; } = string.Empty;
    public string BadgeText { get; init; } = string.Empty;
    public bool IsGroup { get; init; }
    public bool IsImplemented { get; init; } = true;
    public SymbolRegular Icon { get; init; } = SymbolRegular.Document24;
    public ObservableCollection<SidebarNavItemVm> Children { get; } = [];

    [ObservableProperty] private bool _isExpanded = true;
    [ObservableProperty] private bool _isActive;

    public bool HasBadge => !string.IsNullOrWhiteSpace(BadgeText);
    public string ChevronText => IsExpanded ? "▾" : "▸";

    partial void OnIsExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(ChevronText));
    }

    public static SymbolRegular MapIcon(string? routePath, string? iconHint)
    {
        var path = MenuNormalizer.NormalizeRoutePath(routePath);
        return path switch
        {
            RoutePaths.Home => SymbolRegular.Home24,
            "/outbound" or RoutePaths.OutboundReceipt => SymbolRegular.DocumentTable24,
            RoutePaths.OutboundDispatch => SymbolRegular.DocumentAdd24,
            RoutePaths.OutboundFastReceipt => SymbolRegular.CheckmarkCircle24,
            RoutePaths.OutboundReport or RoutePaths.InboundReport => SymbolRegular.DataBarVertical24,
            "/inbound" or RoutePaths.InboundReceipt => SymbolRegular.BoxArrowLeft24,
            RoutePaths.Plan => SymbolRegular.CalendarCheckmark24,
            "/material" or RoutePaths.MaterialList => SymbolRegular.Cube24,
            RoutePaths.MaterialQuote => SymbolRegular.Calculator24,
            "/business_partner" or RoutePaths.PartnerCustomer => SymbolRegular.People24,
            RoutePaths.PartnerSupplier => SymbolRegular.BuildingShop24,
            RoutePaths.PartnerCarrier => SymbolRegular.VehicleTruckProfile24,
            "/finance" or RoutePaths.FinanceAcceptance => SymbolRegular.WalletCreditCard24,
            RoutePaths.FinanceInvoice or RoutePaths.FinanceSupplierInvoice => SymbolRegular.Receipt24,
            RoutePaths.FinanceInvoiceReconciliation => SymbolRegular.DocumentCheckmark24,
            RoutePaths.ImageLibrary => SymbolRegular.Image24,
            "/acl" or RoutePaths.AclUser or RoutePaths.AclRole or RoutePaths.AclMenu
                or RoutePaths.AclApi or RoutePaths.AclDepartment or RoutePaths.AclOperatingEntity
                or RoutePaths.AclAppVersion => SymbolRegular.ShieldKeyhole24,
            _ => SymbolRegular.Document24
        };
    }

    public static List<SidebarNavItemVm> BuildSidebarTree(
        IReadOnlyList<MenuNode> normalizedMenus,
        bool ensureOutboundEntry)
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
            var implemented = desc?.IsImplemented ?? false;
            var badge = implemented
                ? string.Empty
                : (route.StartsWith("/acl", StringComparison.OrdinalIgnoreCase) ? "Web" : "待上线");

            target.Add(new SidebarNavItemVm
            {
                RoutePath = route,
                Title = title,
                GroupTitle = string.IsNullOrWhiteSpace(groupTitle) ? title : groupTitle,
                IsGroup = false,
                IsImplemented = implemented,
                BadgeText = badge,
                Icon = MapIcon(route, node.Meta?.Icon)
            });
        }

        // 兜底保证首页始终位于首位（与 web/src/router/modules/dynamicRouter.ts 一致）
        var hasHome = MenuNormalizer.GetFlatMenuList(normalizedMenus)
            .Any(m => !(m.Meta?.Hidden ?? false) && string.Equals(ResolveMenuRoute(m), RoutePaths.Home, StringComparison.OrdinalIgnoreCase));
        if (!hasHome)
        {
            addedRoutes.Add(RoutePaths.Home);
            items.Add(new SidebarNavItemVm
            {
                RoutePath = RoutePaths.Home,
                Title = "首页",
                GroupTitle = "首页",
                IsGroup = false,
                IsImplemented = true,
                Icon = SymbolRegular.Home24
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

            // 单可见子菜单直接提升为顶级菜单（与 web/src/layout/menu/index.vue:30-40 一致）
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
            var isCoreExpanded = !rootPath.StartsWith("/acl", StringComparison.OrdinalIgnoreCase);
            var groupVm = new SidebarNavItemVm
            {
                RoutePath = rootPath,
                Title = rootTitle,
                GroupTitle = rootTitle,
                IsGroup = true,
                IsExpanded = isCoreExpanded,
                IsImplemented = childVms.Any(c => c.IsImplemented),
                Icon = MapIcon(rootPath, root.Meta?.Icon)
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
                Icon = SymbolRegular.DocumentTable24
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
