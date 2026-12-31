using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Acl;
using ZhengshiWMS.Linux.App.Modules.Finance;
using ZhengshiWMS.Linux.App.Modules.Home;
using ZhengshiWMS.Linux.App.Modules.Inbound;
using ZhengshiWMS.Linux.App.Modules.Materials;
using ZhengshiWMS.Linux.App.Modules.Media;
using ZhengshiWMS.Linux.App.Modules.Outbound;
using ZhengshiWMS.Linux.App.Modules.Partners;
using ZhengshiWMS.Linux.App.Modules.Plan;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;
using ZhengshiWMS.Linux.Infrastructure.Configuration;

namespace ZhengshiWMS.Linux.App.ViewModels;

public enum NavSection
{
    Home,
    OutboundList,
    FastDispatch,
    FastReceipt
}

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly SessionManager _sessionManager;
    private readonly IWmsApiClient _apiClient;
    private readonly OutboundWorkflowService _workflowService;
    private readonly IExcelReportExporter _excelExporter;
    private readonly IClipboardService _clipboard;
    private readonly ILinuxDialogService _dialogs;
    private readonly NavigationService _navigation;

    private HomeViewModel? _homeVm;
    private OutboundListViewModel? _outboundListVm;
    private FastDispatchViewModel? _fastDispatchVm;
    private FastReceiptViewModel? _fastReceiptVm;
    private InboundListViewModel? _inboundListVm;

    [ObservableProperty] private string _currentRoutePath = RoutePaths.Home;
    [ObservableProperty] private string _currentGroupTitle = "首页";
    [ObservableProperty] private string _currentPageTitle = "首页工作台";
    [ObservableProperty] private ObservableObject _currentViewModel;
    [ObservableProperty] private bool _isSidebarCollapsed;
    [ObservableProperty] private string _statusBanner = "已就绪 · Ctrl+K 快速跳转 · F5 刷新当前页 · Ctrl+1/2/3 高频出库直达";
    [ObservableProperty] private bool _isStatusError;
    [ObservableProperty] private bool _isLoggingOut;

    public UserSession Session { get; }
    public NavigationService Navigation => _navigation;
    public ObservableCollection<SidebarNavItemVm> SidebarItems { get; } = [];

    public HomeViewModel HomeVm => _homeVm ??= _navigation.GetOrCreateKeepAlive<HomeViewModel>(RoutePaths.Home);
    public OutboundListViewModel OutboundListVm => _outboundListVm ??= _navigation.GetOrCreateKeepAlive<OutboundListViewModel>(RoutePaths.OutboundReceipt);
    public FastDispatchViewModel FastDispatchVm => _fastDispatchVm ??= _navigation.GetOrCreateKeepAlive<FastDispatchViewModel>(RoutePaths.OutboundDispatch);
    public FastReceiptViewModel FastReceiptVm => _fastReceiptVm ??= _navigation.GetOrCreateKeepAlive<FastReceiptViewModel>(RoutePaths.OutboundFastReceipt);

    public bool CanDispatch { get; }
    public bool CanFastOutbound { get; }
    public bool CanViewOutboundList { get; }
    public bool CanViewOutboundReport { get; }
    public bool CanViewInboundList { get; }
    public bool CanViewInboundReport { get; }
    public bool HasWarehouseShortcuts => CanDispatch || CanFastOutbound;
    public bool IsProductionEnv { get; }
    public string EnvironmentBadge { get; }
    public string VersionText => $"Linux v{LinuxClientConstants.AppVersion}";
    public double SidebarWidth => IsSidebarCollapsed ? 76d : 256d;
    public string SidebarToggleText => IsSidebarCollapsed ? "»" : "« 收起";

    public string UserDisplayName => Session.DisplayName;
    public string UserMetaLine => string.IsNullOrWhiteSpace(Session.DepartmentName)
        ? Session.Mobile
        : $"{Session.DepartmentName} · {Session.Mobile}";
    public string CompanyName => string.IsNullOrWhiteSpace(Session.CompanyName) ? "正时 WMS" : Session.CompanyName;

    public event Action? LoggedOut;

    public MainViewModel(
        UserSession session,
        SessionManager sessionManager,
        IWmsApiClient apiClient,
        OutboundWorkflowService workflowService,
        IExcelReportExporter excelExporter,
        IClipboardService clipboard,
        ILinuxDialogService dialogs)
    {
        Session = session;
        _sessionManager = sessionManager;
        _apiClient = apiClient;
        _workflowService = workflowService;
        _excelExporter = excelExporter;
        _clipboard = clipboard;
        _dialogs = dialogs;

        var buttons = session.Permissions.Buttons;
        CanDispatch = PermissionChecker.CanDispatchOutbound(buttons);
        CanFastOutbound = PermissionChecker.CanFastOutbound(buttons);
        CanViewOutboundList = CanDispatch
            || CanFastOutbound
            || PermissionChecker.CanReceiptOutbound(buttons)
            || PermissionChecker.HasButton(buttons, PermissionCodes.OutboundList)
            || PermissionChecker.HasMenu(session.NormalizedMenus, RoutePaths.OutboundReceipt);
        CanViewOutboundReport = CanViewOutboundList
            || PermissionChecker.HasMenu(session.NormalizedMenus, RoutePaths.OutboundReport);
        CanViewInboundList = PermissionChecker.CanQuickInbound(buttons)
            || PermissionChecker.CanFastInbound(buttons)
            || PermissionChecker.CanFinanceApproveInbound(buttons)
            || PermissionChecker.HasButton(buttons, PermissionCodes.InboundList)
            || PermissionChecker.HasMenu(session.NormalizedMenus, RoutePaths.InboundReceipt);
        CanViewInboundReport = CanViewInboundList
            || PermissionChecker.HasMenu(session.NormalizedMenus, RoutePaths.InboundReport);

        IsProductionEnv = string.Equals(
            session.ApiBaseUrl.Trim().TrimEnd('/'),
            ClientConstants.DefaultApiBaseUrl,
            StringComparison.OrdinalIgnoreCase);
        EnvironmentBadge = IsProductionEnv ? "生产环境" : "测试环境";
        _isSidebarCollapsed = sessionManager.Config.SidebarCollapsed;

        _navigation = new NavigationService(
            fallbackFactory: route => new ModuleComingSoonViewModel(route, r => NavigateToRouteAsync(r)),
            confirmLeaveAsync: (title, prompt) => _dialogs.ConfirmAsync(title, prompt, warning: true));

        RegisterImplementedRoutes();
        BuildDynamicSidebar();
        _navigation.Navigated += OnNavigated;

        var initialRoute = ResolveInitialLandingRoute();
        _currentRoutePath = initialRoute;
        _currentViewModel = initialRoute == RoutePaths.OutboundReceipt ? OutboundListVm : HomeVm;
        UpdateActiveSidebar(initialRoute);
    }

    private void RegisterImplementedRoutes()
    {
        _navigation.Register(new PageRouteRegistration(
            RoutePaths.Home,
            "首页工作台",
            "首页",
            PageCachePolicy.KeepAlive,
            () => _homeVm ??= new HomeViewModel(
                Session,
                _sessionManager,
                _apiClient,
                _dialogs,
                navigateAsync: r => NavigateToRouteAsync(r),
                isRouteImplemented: r => _navigation.IsRouteImplemented(r),
                onOpenNewDispatch: OpenNewDispatch,
                onOpenFastReceipt: OpenFastReceipt,
                onLocateOutboundOrder: LocateOutboundOrder,
                onNotify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.OutboundReceipt,
            "出库单管理",
            "出库管理",
            PageCachePolicy.KeepAlive,
            () => _outboundListVm ??= new OutboundListViewModel(
                _apiClient,
                Session,
                _dialogs,
                onOpenNewDispatch: OpenNewDispatch,
                onOpenEditDispatch: OpenEditDispatch,
                onOpenFastReceipt: OpenFastReceipt,
                onNotify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.OutboundDispatch,
            "极速开单",
            "出库管理",
            PageCachePolicy.KeepAlive,
            () => _fastDispatchVm ??= new FastDispatchViewModel(
                _apiClient,
                Session,
                _dialogs,
                onSaved: code =>
                {
                    HomeVm.RecordRecentDispatch(code);
                    Notify($"送货单 {code} 已保存（状态：待签收）");
                    _ = NavigateToRouteAsync(RoutePaths.OutboundReceipt, bypassGuard: true);
                    if (_outboundListVm is not null) _ = _outboundListVm.RefreshAsync();
                },
                onCancelled: () => _ = NavigateToRouteAsync(RoutePaths.OutboundReceipt, bypassGuard: true),
                onNotify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.OutboundFastReceipt,
            "极速签收",
            "出库管理",
            PageCachePolicy.KeepAlive,
            () => _fastReceiptVm ??= new FastReceiptViewModel(
                _apiClient,
                _workflowService,
                _dialogs,
                onSubmitted: code =>
                {
                    Notify($"极速签收 {code} 已核验入账");
                    if (_outboundListVm is not null) _ = _outboundListVm.RefreshAsync();
                },
                onNotify: Notify,
                canEditCustomer: PermissionChecker.CanEditCustomer(Session.Permissions.Buttons))));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.OutboundReport,
            "出库报表",
            "出库管理",
            PageCachePolicy.DisposeOnLeave,
            () => new OutboundReportViewModel(
                _apiClient,
                Session,
                _dialogs,
                _excelExporter,
                Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.InboundReceipt,
            "入库单管理",
            "入库管理",
            PageCachePolicy.KeepAlive,
            () => _inboundListVm ??= new InboundListViewModel(
                _apiClient,
                Session,
                _dialogs,
                _clipboard,
                Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.InboundReport,
            "入库报表",
            "入库管理",
            PageCachePolicy.DisposeOnLeave,
            () => new InboundReportViewModel(
                _apiClient,
                Session,
                _dialogs,
                _excelExporter,
                Notify)));

        // Phase 4: 往来单位与资金流水
        _navigation.Register(new PageRouteRegistration(
            RoutePaths.PartnerCustomer,
            "客户管理",
            "合作伙伴",
            PageCachePolicy.DisposeOnLeave,
            () => new CustomerListViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.PartnerSupplier,
            "供应商管理",
            "合作伙伴",
            PageCachePolicy.DisposeOnLeave,
            () => new SupplierListViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.PartnerCarrier,
            "承运商管理",
            "合作伙伴",
            PageCachePolicy.DisposeOnLeave,
            () => new CarrierListViewModel(_apiClient, Session, _dialogs, Notify)));

        // Phase 4: 财务票据与进销项发票差额对账
        _navigation.Register(new PageRouteRegistration(
            RoutePaths.FinanceAcceptance,
            "客户承兑",
            "客户财务",
            PageCachePolicy.DisposeOnLeave,
            () => new AcceptanceListViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.FinanceInvoice,
            "销售开票记录",
            "客户财务",
            PageCachePolicy.DisposeOnLeave,
            () => new CustomerInvoiceListViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.FinanceSupplierInvoice,
            "进项发票记录",
            "客户财务",
            PageCachePolicy.DisposeOnLeave,
            () => new SupplierInvoiceListViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.FinanceInvoiceReconciliation,
            "发票差额对账",
            "客户财务",
            PageCachePolicy.DisposeOnLeave,
            () => new InvoiceReconciliationViewModel(_apiClient, Session, _dialogs, _excelExporter, Notify)));

        // Phase 5: 物料、报价、计划与素材库
        _navigation.Register(new PageRouteRegistration(
            RoutePaths.MaterialList,
            "物料清单",
            "物料管理",
            PageCachePolicy.DisposeOnLeave,
            () => new MaterialListViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.MaterialQuote,
            "客户报价管理",
            "物料管理",
            PageCachePolicy.DisposeOnLeave,
            () => new MaterialQuoteViewModel(_apiClient, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.Plan,
            "采购 / 生产计划",
            "计划管理",
            PageCachePolicy.DisposeOnLeave,
            () => new PlanListViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.ImageLibrary,
            "图片素材库",
            "素材管理",
            PageCachePolicy.DisposeOnLeave,
            () => new ImageLibraryViewModel(_apiClient, _dialogs, _clipboard, Notify)));

        // Phase 5: 系统权限与基础配置
        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclUser,
            "用户管理",
            "权限管理",
            PageCachePolicy.DisposeOnLeave,
            () => new AclUserViewModel(_apiClient, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclRole,
            "角色管理",
            "权限管理",
            PageCachePolicy.DisposeOnLeave,
            () => new AclRoleViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclMenu,
            "菜单权限管理",
            "权限管理",
            PageCachePolicy.DisposeOnLeave,
            () => new AclMenuViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclApi,
            "后端接口管理",
            "权限管理",
            PageCachePolicy.DisposeOnLeave,
            () => new AclApiViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclDepartment,
            "部门架构管理",
            "权限管理",
            PageCachePolicy.DisposeOnLeave,
            () => new AclDepartmentViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclOperatingEntity,
            "我方经营主体",
            "权限管理",
            PageCachePolicy.DisposeOnLeave,
            () => new AclOperatingEntityViewModel(_apiClient, Session, _dialogs, Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclAppVersion,
            "客户端版本管理",
            "权限管理",
            PageCachePolicy.DisposeOnLeave,
            () => new AclAppVersionViewModel(_apiClient, Session, _dialogs, Notify)));
    }

    private void BuildDynamicSidebar()
    {
        SidebarItems.Clear();
        var tree = SidebarNavItemVm.BuildSidebarTree(
            Session.NormalizedMenus,
            ensureOutboundEntry: CanViewOutboundList,
            isImplementedChecker: r => _navigation.IsRouteImplemented(r));
        foreach (var item in tree)
        {
            SidebarItems.Add(item);
        }
    }

    private string ResolveInitialLandingRoute()
    {
        var configured = MenuNormalizer.NormalizeRoutePath(_sessionManager.Config.DefaultLandingRoute);
        if (configured == RoutePaths.OutboundReceipt && CanViewOutboundList)
        {
            return RoutePaths.OutboundReceipt;
        }
        return RoutePaths.Home;
    }

    public async Task InitializeAsync()
    {
        await _navigation.NavigateAsync(CurrentRoutePath, bypassGuard: true);
    }

    public void Navigate(NavSection section)
    {
        switch (section)
        {
            case NavSection.Home:
                _ = NavigateToRouteAsync(RoutePaths.Home);
                break;
            case NavSection.OutboundList:
                _ = NavigateToRouteAsync(RoutePaths.OutboundReceipt);
                break;
            case NavSection.FastDispatch:
                OpenNewDispatch();
                break;
            case NavSection.FastReceipt:
                OpenFastReceipt();
                break;
        }
    }

    public Task<bool> NavigateToRouteAsync(string routePath, IReadOnlyDictionary<string, object?>? parameters = null, bool bypassGuard = false)
        => _navigation.NavigateAsync(routePath, parameters, bypassGuard);

    private void OpenNewDispatch()
    {
        if (!CanDispatch)
        {
            Notify("当前账号没有极速开单权限", true);
            return;
        }
        FastDispatchVm.StartCreate();
        _ = NavigateToRouteAsync(RoutePaths.OutboundDispatch);
    }

    private void OpenEditDispatch(OutboundOrderItem order)
    {
        if (!CanDispatch)
        {
            Notify("当前账号没有修改送货单权限", true);
            return;
        }
        _ = NavigateToRouteAsync(RoutePaths.OutboundDispatch);
        _ = FastDispatchVm.StartEditAsync(order);
    }

    private void OpenFastReceipt()
    {
        if (!CanFastOutbound)
        {
            Notify("当前账号没有极速签收权限", true);
            return;
        }
        _ = NavigateToRouteAsync(RoutePaths.OutboundFastReceipt);
    }

    private void LocateOutboundOrder(string orderCode)
    {
        if (string.IsNullOrWhiteSpace(orderCode)) return;
        _ = NavigateToRouteAsync(RoutePaths.OutboundReceipt, new Dictionary<string, object?> { ["locateCode"] = orderCode.Trim() });
    }

    private void OnNavigated(NavigationChangedEventArgs args)
    {
        CurrentRoutePath = args.RoutePath;
        CurrentGroupTitle = args.GroupTitle;
        CurrentPageTitle = args.PageTitle;
        CurrentViewModel = args.ViewModel;
        UpdateActiveSidebar(args.RoutePath);
    }

    private void UpdateActiveSidebar(string activeRoute)
    {
        foreach (var item in SidebarItems)
        {
            if (item.IsGroup)
            {
                var childHit = false;
                foreach (var child in item.Children)
                {
                    child.IsActive = string.Equals(child.RoutePath, activeRoute, StringComparison.OrdinalIgnoreCase);
                    if (child.IsActive) childHit = true;
                }
                item.IsActive = childHit;
                if (childHit) item.IsExpanded = true;
            }
            else
            {
                item.IsActive = string.Equals(item.RoutePath, activeRoute, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    public void Notify(string message, bool isError = false)
    {
        StatusBanner = message;
        IsStatusError = isError;
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        IsSidebarCollapsed = !IsSidebarCollapsed;
        OnPropertyChanged(nameof(SidebarWidth));
        OnPropertyChanged(nameof(SidebarToggleText));
        _sessionManager.Config.SidebarCollapsed = IsSidebarCollapsed;
        _sessionManager.SaveConfig();
    }

    [RelayCommand]
    private async Task ClickSidebarItemAsync(SidebarNavItemVm? item)
    {
        if (item is null) return;
        if (item.IsGroup)
        {
            item.IsExpanded = !item.IsExpanded;
            return;
        }
        await NavigateToRouteAsync(item.RoutePath);
    }

    [RelayCommand]
    private void ShortcutHome() => Navigate(NavSection.Home);

    [RelayCommand]
    private void ShortcutOutboundList() => Navigate(NavSection.OutboundList);

    [RelayCommand]
    private void ShortcutFastDispatch() => Navigate(NavSection.FastDispatch);

    [RelayCommand]
    private void ShortcutFastReceipt() => Navigate(NavSection.FastReceipt);

    [RelayCommand]
    private async Task RefreshCurrentPageAsync()
    {
        if (CurrentViewModel is IRefreshablePage refreshable)
        {
            await refreshable.RefreshPageAsync();
        }
    }

    [RelayCommand]
    private async Task OpenQuickSearchAsync()
    {
        var entries = new List<QuickSearchEntry>
        {
            new(RoutePaths.Home, "首页工作台", "首页", "北京时间问候 · 高频直达 · 刚刚开单补打", "已就绪", true)
        };
        if (CanViewOutboundList)
        {
            entries.Add(new(RoutePaths.OutboundReceipt, "出库单管理", "出库管理", "扫码查单 · 黄联纸单 · 现场签收与 A5R 打印", "已就绪", true));
        }
        if (CanDispatch)
        {
            entries.Add(new(RoutePaths.OutboundDispatch, "极速开单", "出库管理", "三步无价开单并打印 A5R 送货单", "已就绪", true));
        }
        if (CanFastOutbound)
        {
            entries.Add(new(RoutePaths.OutboundFastReceipt, "极速签收", "出库管理", "手写纸单一步带价补录与防重核验", "已就绪", true));
        }
        if (CanViewOutboundReport)
        {
            entries.Add(new(RoutePaths.OutboundReport, "出库报表", "出库管理", "按物料/按单号双视图汇总 · Excel 导出 · A4 横版打印", "已就绪", true));
        }
        if (CanViewInboundList)
        {
            entries.Add(new(RoutePaths.InboundReceipt, "入库单管理", "入库管理", "仓库一步入库 · 极速入库补录 · 财务核价/调价/原单修正/锁单/安全删单", "已就绪", true));
        }
        if (CanViewInboundReport)
        {
            entries.Add(new(RoutePaths.InboundReport, "入库报表", "入库管理", "供应商采购/外协 & 客户退货双方向对账 · Excel 导出 · A4 横版打印", "已就绪", true));
        }
        foreach (var item in SidebarItems)
        {
            if (item.IsGroup)
            {
                foreach (var c in item.Children)
                {
                    if (!entries.Any(e => string.Equals(e.RoutePath, c.RoutePath, StringComparison.OrdinalIgnoreCase)))
                    {
                        entries.Add(new(c.RoutePath, c.Title, c.GroupTitle, c.RoutePath, c.BadgeText, c.IsImplemented));
                    }
                }
            }
            else if (!entries.Any(e => string.Equals(e.RoutePath, item.RoutePath, StringComparison.OrdinalIgnoreCase)))
            {
                entries.Add(new(item.RoutePath, item.Title, item.GroupTitle, item.RoutePath, item.BadgeText, item.IsImplemented));
            }
        }

        var route = await _dialogs.ShowQuickSearchDialogAsync(entries);
        if (!string.IsNullOrWhiteSpace(route))
        {
            await NavigateToRouteAsync(route);
        }
    }

    [RelayCommand]
    private async Task OpenChangePasswordAsync()
    {
        if (await _dialogs.ShowChangePasswordDialogAsync())
        {
            await _dialogs.ShowInfoAsync("密码已修改", "密码修改成功，系统将安全退出，请使用新密码重新登录。");
            await ExecuteLogoutCoreAsync(skipConfirm: true);
        }
    }

    [RelayCommand]
    private Task OpenDiagnosticsAsync() => _dialogs.ShowPhase0DiagnosticsAsync();

    [RelayCommand]
    private Task LogoutAsync() => ExecuteLogoutCoreAsync(skipConfirm: false);

    private async Task ExecuteLogoutCoreAsync(bool skipConfirm)
    {
        if (IsLoggingOut) return;
        if (!skipConfirm)
        {
            var prompt = _navigation.HasAnyUnsavedKeepAliveWork()
                ? "当前有未保存的单据内容，退出登录将清空本地会话并返回登录窗口，确定退出吗？"
                : "确定安全退出当前账号并返回登录窗口吗？";
            if (!await _dialogs.ConfirmAsync("退出登录", prompt, warning: true)) return;
        }

        IsLoggingOut = true;
        try
        {
            await _sessionManager.LogoutAsync();
            LoggedOut?.Invoke();
        }
        finally
        {
            IsLoggingOut = false;
        }
    }

    public bool HasUnsavedWork() => _navigation.HasAnyUnsavedKeepAliveWork();

    public void Dispose()
    {
        _navigation.Navigated -= OnNavigated;
        _navigation.Dispose();
    }
}
