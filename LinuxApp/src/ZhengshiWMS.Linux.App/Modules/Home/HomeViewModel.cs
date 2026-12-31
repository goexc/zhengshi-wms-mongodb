using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Home;

public sealed class QuickLedgerCardVm
{
    public QuickLedgerEntry Entry { get; }
    public bool IsLinuxImplemented { get; }
    public string Path => Entry.Path;
    public string Title => Entry.Title;
    public string Description => Entry.Description;
    public string Badge => IsLinuxImplemented ? "已就绪" : "Phase 2+";
    public string ActionHint => IsLinuxImplemented ? "立即进入 →" : "查看排期 →";

    public QuickLedgerCardVm(QuickLedgerEntry entry, bool isLinuxImplemented)
    {
        Entry = entry;
        IsLinuxImplemented = isLinuxImplemented;
    }
}

public sealed partial class HomeViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly UserSession _session;
    private readonly SessionManager _sessionManager;
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly Func<string, Task> _navigateAsync;
    private readonly Func<string, bool> _isRouteImplemented;
    private readonly Action _onOpenNewDispatch;
    private readonly Action _onOpenFastReceipt;
    private readonly Action<string> _onLocateOutboundOrder;
    private readonly Action<string, bool> _onNotify;

    [ObservableProperty] private string _greetingTitle = string.Empty;
    [ObservableProperty] private string _dateSubtitle = string.Empty;
    [ObservableProperty] private string _avatarMonogram = "仓";
    [ObservableProperty] private string _recentDispatchedCode = string.Empty;
    [ObservableProperty] private string _recentDispatchedTime = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isHomeDefaultLanding;

    public ObservableCollection<QuickLedgerCardVm> QuickEntries { get; } = [];

    public bool CanDispatch { get; }
    public bool CanFastOutbound { get; }
    public bool HasOutboundAccess { get; }
    public bool HasWarehouseHero => CanDispatch || CanFastOutbound || HasOutboundAccess;
    public bool HasRecentDispatch => !string.IsNullOrWhiteSpace(RecentDispatchedCode);
    public bool HasQuickEntries => QuickEntries.Count > 0;
    public string CompanyDisplay => string.IsNullOrWhiteSpace(_session.CompanyName) ? "正时 WMS" : _session.CompanyName;
    public string DepartmentDisplay => string.IsNullOrWhiteSpace(_session.DepartmentName) ? "在线办公" : _session.DepartmentName;
    public string DefaultLandingToggleText => IsHomeDefaultLanding ? "✓ 登录后默认进入首页" : "设为登录后默认首页";

    public HomeViewModel(
        UserSession session,
        SessionManager sessionManager,
        IWmsApiClient apiClient,
        ILinuxDialogService dialogs,
        Func<string, Task> navigateAsync,
        Func<string, bool> isRouteImplemented,
        Action onOpenNewDispatch,
        Action onOpenFastReceipt,
        Action<string> onLocateOutboundOrder,
        Action<string, bool> onNotify)
    {
        _session = session;
        _sessionManager = sessionManager;
        _apiClient = apiClient;
        _dialogs = dialogs;
        _navigateAsync = navigateAsync;
        _isRouteImplemented = isRouteImplemented;
        _onOpenNewDispatch = onOpenNewDispatch;
        _onOpenFastReceipt = onOpenFastReceipt;
        _onLocateOutboundOrder = onLocateOutboundOrder;
        _onNotify = onNotify;

        var buttons = session.Permissions.Buttons;
        CanDispatch = PermissionChecker.CanDispatchOutbound(buttons);
        CanFastOutbound = PermissionChecker.CanFastOutbound(buttons);
        HasOutboundAccess = CanDispatch
            || CanFastOutbound
            || PermissionChecker.CanReceiptOutbound(buttons)
            || PermissionChecker.HasButton(buttons, PermissionCodes.OutboundList)
            || PermissionChecker.HasMenu(session.NormalizedMenus, RoutePaths.OutboundReceipt);

        IsHomeDefaultLanding = string.Equals(
            MenuNormalizer.NormalizeRoutePath(sessionManager.Config.DefaultLandingRoute),
            RoutePaths.Home,
            StringComparison.OrdinalIgnoreCase);

        RefreshGreeting();
        LoadQuickEntries();
    }

    partial void OnRecentDispatchedCodeChanged(string value) => OnPropertyChanged(nameof(HasRecentDispatch));
    partial void OnIsHomeDefaultLandingChanged(bool value) => OnPropertyChanged(nameof(DefaultLandingToggleText));

    public void RefreshGreeting()
    {
        var info = HomeWorkspaceHelper.GetBeijingGreeting();
        GreetingTitle = $"{info.Greeting}，{_session.DisplayName}";
        DateSubtitle = $"{info.DateLabel} {info.WeekdayLabel} · {DepartmentDisplay} · {CompanyDisplay}";
        AvatarMonogram = HomeWorkspaceHelper.GetAvatarMonogram(_session.DisplayName);
    }

    public void LoadQuickEntries()
    {
        QuickEntries.Clear();
        var entries = HomeWorkspaceHelper.CollectQuickEntries(_session.NormalizedMenus, limit: 8);
        if (entries.Count == 0 && HasOutboundAccess)
        {
            entries.Add(new QuickLedgerEntry(
                RoutePaths.OutboundReceipt,
                "出库单管理",
                "扫码查单 · 签收打印与核价",
                "黄联凭证",
                "voucher",
                true,
                "已就绪"));
        }
        foreach (var entry in entries)
        {
            QuickEntries.Add(new QuickLedgerCardVm(entry, _isRouteImplemented(entry.Path)));
        }
        OnPropertyChanged(nameof(HasQuickEntries));
    }

    public void RecordRecentDispatch(string orderCode)
    {
        if (string.IsNullOrWhiteSpace(orderCode)) return;
        RecentDispatchedCode = orderCode.Trim();
        RecentDispatchedTime = BeijingTime.Now.ToString("HH:mm:ss");
    }

    public Task OnNavigatedToAsync(NavigationRequest request)
    {
        RefreshGreeting();
        return Task.CompletedTask;
    }

    public Task RefreshPageAsync()
    {
        RefreshGreeting();
        LoadQuickEntries();
        _onNotify("首页工作台已刷新", false);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void OpenNewDispatch() => _onOpenNewDispatch();

    [RelayCommand]
    private void OpenFastReceipt() => _onOpenFastReceipt();

    [RelayCommand]
    private Task OpenOutboundListAsync() => _navigateAsync(RoutePaths.OutboundReceipt);

    [RelayCommand]
    private Task OpenQuickEntryAsync(QuickLedgerCardVm? card)
        => card is null ? Task.CompletedTask : _navigateAsync(card.Path);

    [RelayCommand]
    private void LocateRecentDispatch()
    {
        if (HasRecentDispatch) _onLocateOutboundOrder(RecentDispatchedCode);
    }

    [RelayCommand]
    private async Task PrintRecentDispatchAsync()
    {
        if (!HasRecentDispatch || IsBusy) return;
        IsBusy = true;
        DeliveryPrintDocument? doc = null;
        try
        {
            var order = await _apiClient.FindOutboundByCodeAsync(RecentDispatchedCode);
            if (order is null)
            {
                await _dialogs.ShowWarningAsync("未找到单据", $"未查询到单号 {RecentDispatchedCode}，请前往出库单列表刷新查看。");
                return;
            }
            var materials = await _apiClient.GetOutboundMaterialsAsync(order.Code);
            var companyTitle = DeliveryPrintTitleResolver.Resolve(order, _session.CompanyName);
            doc = new DeliveryPrintDocument(order, materials, companyTitle);
        }
        catch (Exception ex)
        {
            await _dialogs.ShowErrorAsync("加载送货单失败", ApiErrorFormatter.Format(ex));
        }
        finally
        {
            IsBusy = false;
        }

        if (doc is not null)
        {
            await _dialogs.ShowDeliveryPrintPreviewAsync(doc);
        }
    }

    [RelayCommand]
    private async Task ShowRecentDispatchQrAsync()
    {
        if (!HasRecentDispatch || IsBusy) return;
        IsBusy = true;
        OutboundOrderItem? order = null;
        try
        {
            order = await _apiClient.FindOutboundByCodeAsync(RecentDispatchedCode);
            if (order is null)
            {
                await _dialogs.ShowWarningAsync("未找到单据", $"未查询到单号 {RecentDispatchedCode}。");
                return;
            }
        }
        catch (Exception ex)
        {
            await _dialogs.ShowErrorAsync("加载二维码失败", ApiErrorFormatter.Format(ex));
        }
        finally
        {
            IsBusy = false;
        }

        if (order is not null)
        {
            await _dialogs.ShowOrderQrCodeAsync(order, () => PrintRecentDispatchAsync());
        }
    }

    [RelayCommand]
    private void ToggleDefaultLanding()
    {
        var nextRoute = IsHomeDefaultLanding ? RoutePaths.OutboundReceipt : RoutePaths.Home;
        _sessionManager.Config.DefaultLandingRoute = nextRoute;
        _sessionManager.SaveConfig();
        IsHomeDefaultLanding = nextRoute == RoutePaths.Home;
        _onNotify(IsHomeDefaultLanding
            ? "已设为登录后默认进入「首页工作台」"
            : "已设为登录后默认进入「出库单管理」", false);
    }
}
