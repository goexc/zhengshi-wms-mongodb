using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Modules.Acl;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Modules.Finance;
using ZhengshiWMS.App.Modules.Home;
using ZhengshiWMS.App.Modules.Inbound;
using ZhengshiWMS.App.Modules.Materials;
using ZhengshiWMS.App.Modules.Media;
using ZhengshiWMS.App.Modules.Outbound;
using ZhengshiWMS.App.Modules.Partners;
using ZhengshiWMS.App.Modules.Plan;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Infrastructure.Export;

namespace ZhengshiWMS.App.ViewModels;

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
    private readonly IDialogService _dialogs;
    private readonly IAppUpdateService? _updateService;
    private readonly IAttachmentFileService? _attachmentFileService;
    private readonly IExcelReportExporter _excelExporter;
    private readonly IClipboardService? _clipboardService;
    private readonly NavigationService _navigation;

    private HomeViewModel? _homeVm;
    private OutboundListViewModel? _outboundListVm;
    private FastDispatchViewModel? _fastDispatchVm;
    private FastReceiptViewModel? _fastReceiptVm;
    private InboundListViewModel? _inboundListVm;
    private AppVersionCheckData? _availableUpdate;
    private bool _checkingUpdate;

    [ObservableProperty] private NavSection _activeSection = NavSection.Home;
    [ObservableProperty] private string _currentRoutePath = RoutePaths.Home;
    [ObservableProperty] private string _currentGroupTitle = "首页";
    [ObservableProperty] private string _currentPageTitle = "首页工作台";
    [ObservableProperty] private ObservableObject _currentViewModel;
    [ObservableProperty] private bool _isSidebarCollapsed;
    [ObservableProperty] private string _statusBanner = "已就绪 · Ctrl+K 可快速搜索跳转功能 · 点右上角「×」收起到托盘常驻";
    [ObservableProperty] private bool _isStatusError;
    [ObservableProperty] private bool _isLoggingOut;
    [ObservableProperty] private bool _hasAvailableUpdate;
    [ObservableProperty] private string _updateBadgeText = string.Empty;

    public UserSession Session { get; }
    public NavigationService Navigation => _navigation;
    public ObservableCollection<SidebarNavItemVm> SidebarItems { get; } = [];
    public ObservableCollection<SidebarNavItemVm> CollapsedRailItems { get; } = [];

    public HomeViewModel HomeVm => _homeVm ??= _navigation.GetOrCreateKeepAlive<HomeViewModel>(RoutePaths.Home);
    public OutboundListViewModel OutboundListVm => _outboundListVm ??= _navigation.GetOrCreateKeepAlive<OutboundListViewModel>(RoutePaths.OutboundReceipt);
    public FastDispatchViewModel FastDispatchVm => _fastDispatchVm ??= _navigation.GetOrCreateKeepAlive<FastDispatchViewModel>(RoutePaths.OutboundDispatch);
    public FastReceiptViewModel FastReceiptVm => _fastReceiptVm ??= _navigation.GetOrCreateKeepAlive<FastReceiptViewModel>(RoutePaths.OutboundFastReceipt);
    public InboundListViewModel InboundListVm => _inboundListVm ??= _navigation.GetOrCreateKeepAlive<InboundListViewModel>(RoutePaths.InboundReceipt);

    public bool CanDispatch { get; }
    public bool CanReceipt { get; }
    public bool CanFastOutbound { get; }
    public bool CanViewOutboundList { get; }
    public bool HasWarehouseShortcuts => CanDispatch || CanFastOutbound;
    public bool IsProductionEnv { get; }
    public string EnvironmentBadge { get; }
    public string VersionText => $"v{ClientConstants.AppVersion}";
    public double SidebarWidth => IsSidebarCollapsed ? 74d : 256d;
    public string SidebarToggleTip => IsSidebarCollapsed ? "展开导航栏" : "收起导航栏";

    public string UserDisplayName => Session.DisplayName;
    public string UserMetaLine => string.IsNullOrWhiteSpace(Session.DepartmentName)
        ? Session.Mobile
        : $"{Session.DepartmentName} · {Session.Mobile}";
    public string CompanyName => string.IsNullOrWhiteSpace(Session.CompanyName) ? "正时 WMS" : Session.CompanyName;

    public bool IsHomeActive => string.Equals(CurrentRoutePath, RoutePaths.Home, StringComparison.OrdinalIgnoreCase);
    public bool IsOutboundListActive => string.Equals(CurrentRoutePath, RoutePaths.OutboundReceipt, StringComparison.OrdinalIgnoreCase);
    public bool IsFastDispatchActive => string.Equals(CurrentRoutePath, RoutePaths.OutboundDispatch, StringComparison.OrdinalIgnoreCase);
    public bool IsFastReceiptActive => string.Equals(CurrentRoutePath, RoutePaths.OutboundFastReceipt, StringComparison.OrdinalIgnoreCase);

    public event Action? LoggedOut;

    public MainViewModel(
        UserSession session,
        SessionManager sessionManager,
        IWmsApiClient apiClient,
        OutboundWorkflowService workflowService,
        IDialogService dialogs,
        IAppUpdateService? updateService = null,
        IAttachmentFileService? attachmentFileService = null,
        IExcelReportExporter? excelExporter = null,
        IClipboardService? clipboardService = null)
    {
        Session = session;
        _sessionManager = sessionManager;
        _apiClient = apiClient;
        _workflowService = workflowService;
        _dialogs = dialogs;
        _updateService = updateService;
        _attachmentFileService = attachmentFileService;
        _excelExporter = excelExporter ?? new ClosedXmlReportExporter();
        _clipboardService = clipboardService;

        var buttons = session.Permissions.Buttons;
        CanDispatch = PermissionChecker.CanDispatchOutbound(buttons);
        CanReceipt = PermissionChecker.CanReceiptOutbound(buttons);
        CanFastOutbound = PermissionChecker.CanFastOutbound(buttons);
        CanViewOutboundList = CanDispatch
            || CanReceipt
            || CanFastOutbound
            || PermissionChecker.HasButton(buttons, PermissionCodes.OutboundList)
            || PermissionChecker.HasMenu(session.NormalizedMenus, RoutePaths.OutboundReceipt);

        IsProductionEnv = string.Equals(
            session.ApiBaseUrl.Trim().TrimEnd('/'),
            ClientConstants.DefaultApiBaseUrl,
            StringComparison.OrdinalIgnoreCase);
        EnvironmentBadge = IsProductionEnv ? "生产环境" : "测试环境";
        _isSidebarCollapsed = sessionManager.Config.SidebarCollapsed;

        _navigation = new NavigationService(
            fallbackFactory: route => new ModuleComingSoonViewModel(route, r => NavigateToRouteAsync(r)),
            confirmLeave: (title, prompt) => _dialogs.Confirm(title, prompt, warning: true));

        RegisterCoreRoutes();
        BuildDynamicSidebar();

        _navigation.Navigated += OnNavigated;

        // 决定登录后的初始落位页（默认 /home，尊重用户配置）
        var initialRoute = ResolveInitialLandingRoute();
        _currentRoutePath = initialRoute;
        _currentViewModel = initialRoute == RoutePaths.OutboundReceipt
            ? OutboundListVm
            : HomeVm;
        ApplyRouteState(initialRoute, initialRoute == RoutePaths.OutboundReceipt ? "出库管理" : "首页", initialRoute == RoutePaths.OutboundReceipt ? "出库单管理" : "首页工作台");
    }

    private void RegisterCoreRoutes()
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
                onOpenNewDispatch: OpenNewDispatch,
                onOpenFastReceipt: OpenFastReceipt,
                onLocateOutboundOrder: LocateOutboundOrder,
                onNotify: Notify,
                onCheckUpdateAsync: () => CheckForUpdatesAsync(silent: false))));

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
                    Notify($"送货单 {code} 已保存（状态：已出库/待签收）");
                    Navigate(NavSection.OutboundList);
                    if (_outboundListVm is not null)
                    {
                        _ = _outboundListVm.RefreshAsync();
                    }
                },
                onCancelled: () => Navigate(NavSection.OutboundList),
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
                    Notify($"极速签收 {code} 已完成并核验入账");
                    if (_outboundListVm is not null)
                    {
                        _ = _outboundListVm.RefreshAsync();
                    }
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
                onNotify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.InboundReceipt,
            "入库单管理",
            "入库管理",
            PageCachePolicy.KeepAlive,
            () => _inboundListVm ??= new InboundListViewModel(
                _apiClient,
                Session,
                _dialogs,
                onNotify: Notify,
                clipboard: _clipboardService)));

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
                onNotify: Notify)));

        // Phase 4: 合作伙伴
        _navigation.Register(new PageRouteRegistration(
            RoutePaths.PartnerCustomer,
            "客户管理",
            "合作伙伴",
            PageCachePolicy.KeepAlive,
            () => new CustomerListViewModel(
                _apiClient,
                Session,
                _dialogs,
                navigateAsync: (route, parameters) => NavigateToRouteWithParametersAsync(route, parameters),
                onNotify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.PartnerSupplier,
            "供应商管理",
            "合作伙伴",
            PageCachePolicy.KeepAlive,
            () => new SupplierListViewModel(
                _apiClient,
                Session,
                _dialogs,
                onNotify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.PartnerCarrier,
            "承运商管理",
            "合作伙伴",
            PageCachePolicy.KeepAlive,
            () => new CarrierListViewModel(
                _apiClient,
                Session,
                _dialogs,
                onNotify: Notify)));

        // Phase 4: 客户财务
        _navigation.Register(new PageRouteRegistration(
            RoutePaths.FinanceAcceptance,
            "客户承兑",
            "客户财务",
            PageCachePolicy.KeepAlive,
            () => new FinanceDocumentLedgerViewModel(
                _apiClient,
                Session,
                _dialogs,
                FinanceDocumentKind.Acceptance,
                onNotify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.FinanceInvoice,
            "销售开票记录",
            "客户财务",
            PageCachePolicy.KeepAlive,
            () => new FinanceDocumentLedgerViewModel(
                _apiClient,
                Session,
                _dialogs,
                FinanceDocumentKind.CustomerInvoice,
                onNotify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.FinanceSupplierInvoice,
            "进项发票记录",
            "客户财务",
            PageCachePolicy.KeepAlive,
            () => new FinanceDocumentLedgerViewModel(
                _apiClient,
                Session,
                _dialogs,
                FinanceDocumentKind.SupplierInvoice,
                onNotify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.FinanceInvoiceReconciliation,
            "发票差额对账",
            "客户财务",
            PageCachePolicy.DisposeOnLeave,
            () => new InvoiceReconciliationViewModel(
                _apiClient,
                Session,
                _dialogs,
                _excelExporter,
                onNotify: Notify)));

        // Phase 5: 物料清单、客户新料报价、计划管理与素材图库
        _navigation.Register(new PageRouteRegistration(
            RoutePaths.MaterialList,
            "物料管理",
            "物料管理",
            PageCachePolicy.KeepAlive,
            () => new MaterialListViewModel(
                _apiClient,
                Session,
                _dialogs,
                notify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.MaterialQuote,
            "客户新增物料报价",
            "物料管理",
            PageCachePolicy.KeepAlive,
            () => new MaterialQuoteListViewModel(
                _apiClient,
                _dialogs,
                notify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.Plan,
            "计划管理",
            "计划管理",
            PageCachePolicy.KeepAlive,
            () => new PlanListViewModel(
                _apiClient,
                Session,
                _dialogs,
                notify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.ImageLibrary,
            "素材管理",
            "素材管理",
            PageCachePolicy.DisposeOnLeave,
            () => new ImageLibraryViewModel(
                _apiClient,
                _dialogs,
                _clipboardService,
                notify: Notify)));

        // Phase 6: 权限管理与系统配置
        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclUser,
            "用户管理",
            "权限管理",
            PageCachePolicy.KeepAlive,
            () => new AclUserListViewModel(
                _apiClient,
                _dialogs,
                notify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclRole,
            "角色管理",
            "权限管理",
            PageCachePolicy.KeepAlive,
            () => new AclRoleListViewModel(
                _apiClient,
                Session,
                _dialogs,
                notify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclMenu,
            "菜单管理",
            "权限管理",
            PageCachePolicy.KeepAlive,
            () => new AclMenuListViewModel(
                _apiClient,
                Session,
                _dialogs,
                notify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclApi,
            "接口管理",
            "权限管理",
            PageCachePolicy.KeepAlive,
            () => new AclApiListViewModel(
                _apiClient,
                Session,
                _dialogs,
                notify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclDepartment,
            "部门管理",
            "权限管理",
            PageCachePolicy.KeepAlive,
            () => new AclDepartmentListViewModel(
                _apiClient,
                Session,
                _dialogs,
                notify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclOperatingEntity,
            "经营主体",
            "权限管理",
            PageCachePolicy.KeepAlive,
            () => new OperatingEntityListViewModel(
                _apiClient,
                Session,
                _dialogs,
                notify: Notify)));

        _navigation.Register(new PageRouteRegistration(
            RoutePaths.AclAppVersion,
            "移动端版本管理",
            "权限管理",
            PageCachePolicy.KeepAlive,
            () => new AppVersionListViewModel(
                _apiClient,
                Session,
                _dialogs,
                notify: Notify)));
    }

    private void BuildDynamicSidebar()
    {
        SidebarItems.Clear();
        CollapsedRailItems.Clear();

        var ensureOutbound = CanDispatch
            || CanReceipt
            || CanFastOutbound
            || PermissionChecker.HasButton(Session.Permissions.Buttons, PermissionCodes.OutboundList);

        var tree = SidebarNavItemVm.BuildSidebarTree(Session.NormalizedMenus, ensureOutbound);
        foreach (var item in tree)
        {
            SidebarItems.Add(item);
            if (item.IsGroup && item.Children.Count > 0)
            {
                CollapsedRailItems.Add(item.Children[0]);
            }
            else
            {
                CollapsedRailItems.Add(item);
            }
        }
    }

    private string ResolveInitialLandingRoute()
    {
        var configured = MenuNormalizer.NormalizeRoutePath(_sessionManager.Config.DefaultLandingRoute);
        if (string.IsNullOrEmpty(configured) || !_navigation.IsRouteImplemented(configured))
        {
            return RoutePaths.Home;
        }
        if (string.Equals(configured, RoutePaths.OutboundReceipt, StringComparison.OrdinalIgnoreCase) && !CanViewOutboundList)
        {
            return RoutePaths.Home;
        }
        if (string.Equals(configured, RoutePaths.OutboundDispatch, StringComparison.OrdinalIgnoreCase) && !CanDispatch)
        {
            return RoutePaths.Home;
        }
        if (string.Equals(configured, RoutePaths.OutboundFastReceipt, StringComparison.OrdinalIgnoreCase) && !CanFastOutbound)
        {
            return RoutePaths.Home;
        }
        return configured;
    }

    public async Task InitializeAsync()
    {
        await NavigateToRouteAsync(CurrentRoutePath);
        _ = CheckForUpdatesAsync(silent: true);
    }

    partial void OnIsSidebarCollapsedChanged(bool value)
    {
        OnPropertyChanged(nameof(SidebarWidth));
        OnPropertyChanged(nameof(SidebarToggleTip));
        try
        {
            _sessionManager.Config.SidebarCollapsed = value;
            _sessionManager.SaveConfig();
        }
        catch
        {
            // ignore config save errors
        }
    }

    partial void OnCurrentRoutePathChanged(string value)
    {
        OnPropertyChanged(nameof(IsHomeActive));
        OnPropertyChanged(nameof(IsOutboundListActive));
        OnPropertyChanged(nameof(IsFastDispatchActive));
        OnPropertyChanged(nameof(IsFastReceiptActive));
    }

    private void OnNavigated(NavigationChangedEventArgs args)
    {
        CurrentViewModel = args.ViewModel;
        ApplyRouteState(args.RoutePath, args.GroupTitle, args.PageTitle);
    }

    private void ApplyRouteState(string routePath, string groupTitle, string pageTitle)
    {
        CurrentRoutePath = routePath;
        CurrentGroupTitle = groupTitle;
        CurrentPageTitle = pageTitle;
        ActiveSection = routePath switch
        {
            RoutePaths.OutboundReceipt => NavSection.OutboundList,
            RoutePaths.OutboundDispatch => NavSection.FastDispatch,
            RoutePaths.OutboundFastReceipt => NavSection.FastReceipt,
            _ => NavSection.Home
        };
        SyncSidebarActiveState(routePath);
    }

    private void SyncSidebarActiveState(string routePath)
    {
        foreach (var item in SidebarItems)
        {
            if (item.IsGroup)
            {
                var childActive = false;
                foreach (var child in item.Children)
                {
                    var match = string.Equals(child.RoutePath, routePath, StringComparison.OrdinalIgnoreCase);
                    child.IsActive = match;
                    if (match) childActive = true;
                }
                item.IsActive = childActive;
                if (childActive) item.IsExpanded = true;
            }
            else
            {
                item.IsActive = string.Equals(item.RoutePath, routePath, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [RelayCommand]
    public void Navigate(NavSection section)
    {
        var targetRoute = section switch
        {
            NavSection.OutboundList => RoutePaths.OutboundReceipt,
            NavSection.FastDispatch => RoutePaths.OutboundDispatch,
            NavSection.FastReceipt => RoutePaths.OutboundFastReceipt,
            _ => RoutePaths.Home
        };
        _ = NavigateToRouteAsync(targetRoute);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    public Task NavigateToRouteAsync(string? routePath)
        => NavigateToRouteWithParametersAsync(routePath, null);

    public async Task NavigateToRouteWithParametersAsync(string? routePath, IReadOnlyDictionary<string, object?>? parameters)
    {
        var normalized = MenuNormalizer.NormalizeRoutePath(routePath);
        if (string.IsNullOrEmpty(normalized))
        {
            normalized = RoutePaths.Home;
        }

        if (string.Equals(normalized, RoutePaths.OutboundReceipt, StringComparison.OrdinalIgnoreCase) && !CanViewOutboundList)
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有出库单列表查看权限。");
            return;
        }
        if (string.Equals(normalized, RoutePaths.OutboundDispatch, StringComparison.OrdinalIgnoreCase))
        {
            var isEditMode = parameters is not null
                && parameters.TryGetValue("edit_mode", out var flag)
                && flag is true;
            var allowed = isEditMode
                ? PermissionChecker.CanEditUnsignedOutbound(Session.Permissions.Buttons)
                : CanDispatch;
            if (!allowed)
            {
                _dialogs.ShowWarning("没有权限", isEditMode ? "当前账号没有修改未签收送货单的权限。" : "当前账号没有极速开单权限。");
                return;
            }
        }
        if (string.Equals(normalized, RoutePaths.OutboundFastReceipt, StringComparison.OrdinalIgnoreCase) && !CanFastOutbound)
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有极速签收（含价格补录）权限。");
            return;
        }

        var moved = await _navigation.NavigateAsync(normalized, parameters);
        if (!moved) return;

        if (string.Equals(normalized, RoutePaths.OutboundReceipt, StringComparison.OrdinalIgnoreCase))
        {
            _ = OutboundListVm.EnsureInitializedAsync();
        }
        else if (string.Equals(normalized, RoutePaths.OutboundDispatch, StringComparison.OrdinalIgnoreCase))
        {
            _ = FastDispatchVm.EnsureCustomersLoadedAsync();
        }
        else if (string.Equals(normalized, RoutePaths.OutboundFastReceipt, StringComparison.OrdinalIgnoreCase))
        {
            _ = FastReceiptVm.EnsureCustomersLoadedAsync();
        }
    }

    [RelayCommand]
    private void ToggleSidebarGroup(SidebarNavItemVm? item)
    {
        if (item is null) return;
        if (item.IsGroup)
        {
            item.IsExpanded = !item.IsExpanded;
        }
        else
        {
            _ = NavigateToRouteAsync(item.RoutePath);
        }
    }

    [RelayCommand]
    private void ToggleSidebarCollapsed()
    {
        IsSidebarCollapsed = !IsSidebarCollapsed;
    }

    [RelayCommand]
    public void OpenNewDispatch()
    {
        if (!CanDispatch)
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有极速开单权限。");
            return;
        }
        if (_fastDispatchVm is { IsDirty: true } && !_dialogs.Confirm("放弃当前草稿", "极速开单页存在未保存内容，是否清空并新建送货单？", warning: true))
        {
            Navigate(NavSection.FastDispatch);
            return;
        }
        FastDispatchVm.StartCreate();
        Navigate(NavSection.FastDispatch);
    }

    public void OpenEditDispatch(OutboundOrderItem order)
    {
        _ = OpenEditDispatchAsync(order);
    }

    private async Task OpenEditDispatchAsync(OutboundOrderItem order)
    {
        if (!PermissionChecker.CanEditUnsignedOutbound(Session.Permissions.Buttons))
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有修改未签收送货单的权限。");
            return;
        }
        if (!string.Equals(order.Status, OutboundStatuses.Dispatched, StringComparison.Ordinal))
        {
            _dialogs.ShowWarning("无法修改", "仅「待签收（已出库）」状态的送货单允许修改。");
            return;
        }
        if (_fastDispatchVm is { IsDirty: true } && !_dialogs.Confirm("放弃当前草稿", "极速开单页存在未保存内容，是否放弃并载入所选送货单？", warning: true))
        {
            await NavigateToRouteWithParametersAsync(RoutePaths.OutboundDispatch, new Dictionary<string, object?> { ["edit_mode"] = true });
            return;
        }
        await NavigateToRouteWithParametersAsync(RoutePaths.OutboundDispatch, new Dictionary<string, object?> { ["edit_mode"] = true });
        if (string.Equals(CurrentRoutePath, RoutePaths.OutboundDispatch, StringComparison.OrdinalIgnoreCase))
        {
            await FastDispatchVm.StartEditAsync(order);
        }
    }

    [RelayCommand]
    public void OpenFastReceipt()
    {
        if (!CanFastOutbound)
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有极速签收权限。");
            return;
        }
        Navigate(NavSection.FastReceipt);
    }

    public void LocateOutboundOrder(string orderCode)
    {
        _ = LocateOutboundOrderAsync(orderCode);
    }

    private async Task LocateOutboundOrderAsync(string orderCode)
    {
        await NavigateToRouteAsync(RoutePaths.OutboundReceipt);
        if (string.Equals(CurrentRoutePath, RoutePaths.OutboundReceipt, StringComparison.OrdinalIgnoreCase))
        {
            await OutboundListVm.LocateOrderAsync(orderCode);
        }
    }

    [RelayCommand]
    private void OpenQuickSearch()
    {
        var entries = BuildQuickSearchEntries();
        var pickedRoute = _dialogs.ShowQuickSearchDialog(entries);
        if (!string.IsNullOrWhiteSpace(pickedRoute))
        {
            _ = NavigateToRouteAsync(pickedRoute);
        }
    }

    public IReadOnlyList<QuickSearchEntry> BuildQuickSearchEntries()
    {
        var list = new List<QuickSearchEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string route, string title, string group, string desc, string badge, bool implemented)
        {
            var norm = MenuNormalizer.NormalizeRoutePath(route);
            if (string.IsNullOrEmpty(norm) || !seen.Add(norm)) return;
            list.Add(new QuickSearchEntry(norm, title, group, desc, badge, implemented));
        }

        TryAdd(RoutePaths.Home, "首页工作台", "首页", "仓库高频作业与常用账簿直达", "已就绪", true);
        if (CanDispatch)
        {
            TryAdd(RoutePaths.OutboundDispatch, "极速开单", "出库管理", "三步开具无价送货单并打印 A5", "快捷 Ctrl+2", true);
        }
        if (CanFastOutbound)
        {
            TryAdd(RoutePaths.OutboundFastReceipt, "极速签收", "出库管理", "手写纸单一步带价补录与回读核验", "快捷 Ctrl+3", true);
        }

        foreach (var item in SidebarItems)
        {
            if (item.IsGroup)
            {
                foreach (var child in item.Children)
                {
                    var d = HomeWorkspaceHelper.FindModule(child.RoutePath);
                    TryAdd(child.RoutePath, child.Title, item.Title, d?.Description ?? child.RoutePath, d?.PhaseLabel ?? (child.IsImplemented ? "已就绪" : "待上线"), child.IsImplemented);
                }
            }
            else
            {
                var d = HomeWorkspaceHelper.FindModule(item.RoutePath);
                TryAdd(item.RoutePath, item.Title, item.GroupTitle, d?.Description ?? item.RoutePath, d?.PhaseLabel ?? (item.IsImplemented ? "已就绪" : "待上线"), item.IsImplemented);
            }
        }

        return list;
    }

    [RelayCommand]
    private async Task RefreshCurrentAsync()
    {
        if (CurrentViewModel is IRefreshablePage refreshable)
        {
            await refreshable.RefreshPageAsync();
            return;
        }
        switch (ActiveSection)
        {
            case NavSection.OutboundList:
                await OutboundListVm.RefreshAsync();
                break;
            case NavSection.FastDispatch:
                await FastDispatchVm.ReloadCustomersAsync();
                break;
            case NavSection.FastReceipt:
                await FastReceiptVm.ReloadCustomersAsync();
                break;
        }
    }

    [RelayCommand]
    private async Task OpenChangePasswordAsync()
    {
        if (HasUnsavedWork
            && !_dialogs.Confirm("存在未保存草稿", "修改密码成功后将强制退出登录，当前开单或签收页面存在未保存内容，是否继续修改密码？", warning: true))
        {
            return;
        }
        if (!_dialogs.ShowChangePasswordDialog())
        {
            return;
        }
        _dialogs.ShowInfo("密码修改成功", "登录密码已更新，请使用新密码重新登录。");
        await _sessionManager.LogoutAsync();
        _attachmentFileService?.CleanupPreviewCache();
        LoggedOut?.Invoke();
    }

    [RelayCommand]
    private Task CheckUpdateCommandActionAsync() => CheckForUpdatesAsync(silent: false);

    public async Task CheckForUpdatesAsync(bool silent)
    {
        if (_updateService is null || _checkingUpdate) return;
        _checkingUpdate = true;
        try
        {
            var info = await _updateService.CheckForUpdatesAsync();
            if (info.HasUpdate && !string.IsNullOrWhiteSpace(info.LatestVersionName))
            {
                _availableUpdate = info;
                HasAvailableUpdate = true;
                UpdateBadgeText = $"新版本 v{info.LatestVersionName}";
                HomeVm.SetUpdateBanner(info);

                var isForce = string.Equals(info.UpdateMode?.Trim(), "force", StringComparison.OrdinalIgnoreCase);
                if (!silent || isForce)
                {
                    _dialogs.ShowAppUpdateDialog(info);
                }
            }
            else
            {
                _availableUpdate = null;
                HasAvailableUpdate = false;
                UpdateBadgeText = string.Empty;
                HomeVm.SetUpdateBanner(null);
                if (!silent)
                {
                    _dialogs.ShowInfo("已是最新版本", $"当前正时 WMS Windows 客户端 v{ClientConstants.AppVersion} 已是最新版本。");
                }
            }
        }
        catch (Exception ex)
        {
            if (!silent)
            {
                _dialogs.ShowWarning("检查更新失败", ApiErrorFormatter.Format(ex));
            }
        }
        finally
        {
            _checkingUpdate = false;
        }
    }

    public bool HasUnsavedWork =>
        (_fastDispatchVm?.IsDirty ?? false)
        || (_fastReceiptVm?.IsDirty ?? false)
        || _navigation.HasAnyUnsavedKeepAliveWork();

    [RelayCommand]
    private async Task LogoutAsync()
    {
        if (IsLoggingOut) return;

        var prompt = HasUnsavedWork
            ? "当前开单或签收页面存在尚未提交的内容，确定要退出登录并返回登录窗口吗？"
            : "确定要退出当前账号登录吗？";
        if (!_dialogs.Confirm("退出登录", prompt, warning: HasUnsavedWork))
        {
            return;
        }

        IsLoggingOut = true;
        Notify("正在安全退出并注销线上令牌……");
        try
        {
            await _sessionManager.LogoutAsync();
            _attachmentFileService?.CleanupPreviewCache();
            LoggedOut?.Invoke();
        }
        finally
        {
            IsLoggingOut = false;
        }
    }

    private void Notify(string message, bool isError = false)
    {
        IsStatusError = isError;
        StatusBanner = message;
    }

    public void Dispose()
    {
        _navigation.Navigated -= OnNavigated;
        _navigation.Dispose();
    }
}
