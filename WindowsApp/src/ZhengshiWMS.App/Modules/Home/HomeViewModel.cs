using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Home;

public sealed class QuickLedgerCardVm
{
    public QuickLedgerEntry Entry { get; }
    public string Path => Entry.Path;
    public string Title => Entry.Title;
    public string Description => Entry.Description;
    public string Badge => Entry.Badge;
    public string PhaseLabel => Entry.PhaseLabel;
    public bool IsImplemented => Entry.IsImplemented;
    public string ActionHint => Entry.IsImplemented ? "立即进入 →" : $"查看规划 ({Entry.PhaseLabel}) →";

    public QuickLedgerCardVm(QuickLedgerEntry entry) => Entry = entry;
}

public sealed partial class HomeViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly UserSession _session;
    private readonly SessionManager _sessionManager;
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Func<string, Task> _navigateAsync;
    private readonly Action _onOpenNewDispatch;
    private readonly Action _onOpenFastReceipt;
    private readonly Action<string> _onLocateOutboundOrder;
    private readonly Action<string, bool> _onNotify;
    private readonly Func<Task> _onCheckUpdateAsync;

    [ObservableProperty] private string _greetingTitle = string.Empty;
    [ObservableProperty] private string _dateSubtitle = string.Empty;
    [ObservableProperty] private string _avatarMonogram = "仓";
    [ObservableProperty] private string _recentDispatchedCode = string.Empty;
    [ObservableProperty] private string _recentDispatchedTime = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isHomeDefaultLanding;
    [ObservableProperty] private string _updateBannerText = string.Empty;

    public ObservableCollection<QuickLedgerCardVm> QuickEntries { get; } = [];

    public bool CanDispatch { get; }
    public bool CanFastOutbound { get; }
    public bool HasOutboundAccess { get; }
    public bool HasWarehouseHero => CanDispatch || CanFastOutbound || HasOutboundAccess;
    public bool HasRecentDispatch => !string.IsNullOrWhiteSpace(RecentDispatchedCode);
    public bool HasUpdateBanner => !string.IsNullOrWhiteSpace(UpdateBannerText);
    public bool HasQuickEntries => QuickEntries.Count > 0;
    public string CompanyDisplay => string.IsNullOrWhiteSpace(_session.CompanyName) ? "正时 WMS" : _session.CompanyName;
    public string DepartmentDisplay => string.IsNullOrWhiteSpace(_session.DepartmentName) ? "在线办公" : _session.DepartmentName;
    public string DefaultLandingToggleText => IsHomeDefaultLanding ? "✓ 登录后默认进入首页" : "设为登录后默认首页";

    public HomeViewModel(
        UserSession session,
        SessionManager sessionManager,
        IWmsApiClient apiClient,
        IDialogService dialogs,
        Func<string, Task> navigateAsync,
        Action onOpenNewDispatch,
        Action onOpenFastReceipt,
        Action<string> onLocateOutboundOrder,
        Action<string, bool> onNotify,
        Func<Task> onCheckUpdateAsync)
    {
        _session = session;
        _sessionManager = sessionManager;
        _apiClient = apiClient;
        _dialogs = dialogs;
        _navigateAsync = navigateAsync;
        _onOpenNewDispatch = onOpenNewDispatch;
        _onOpenFastReceipt = onOpenFastReceipt;
        _onLocateOutboundOrder = onLocateOutboundOrder;
        _onNotify = onNotify;
        _onCheckUpdateAsync = onCheckUpdateAsync;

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

    partial void OnRecentDispatchedCodeChanged(string value)
        => OnPropertyChanged(nameof(HasRecentDispatch));

    partial void OnUpdateBannerTextChanged(string value)
        => OnPropertyChanged(nameof(HasUpdateBanner));

    partial void OnIsHomeDefaultLandingChanged(bool value)
        => OnPropertyChanged(nameof(DefaultLandingToggleText));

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
            QuickEntries.Add(new QuickLedgerCardVm(entry));
        }
        OnPropertyChanged(nameof(HasQuickEntries));
    }

    public void RecordRecentDispatch(string orderCode)
    {
        if (string.IsNullOrWhiteSpace(orderCode)) return;
        RecentDispatchedCode = orderCode.Trim();
        RecentDispatchedTime = BeijingTime.Now.ToString("HH:mm:ss");
    }

    public void SetUpdateBanner(AppVersionCheckData? versionInfo)
    {
        if (versionInfo is not null && versionInfo.HasUpdate && !string.IsNullOrWhiteSpace(versionInfo.LatestVersionName))
        {
            UpdateBannerText = $"发现 Windows 客户端新版本 v{versionInfo.LatestVersionName}（当前 v{ClientConstants.AppVersion}），点击查看更新详情";
        }
        else
        {
            UpdateBannerText = string.Empty;
        }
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
    {
        if (card is null) return Task.CompletedTask;
        return _navigateAsync(card.Path);
    }

    [RelayCommand]
    private void LocateRecentDispatch()
    {
        if (!HasRecentDispatch) return;
        _onLocateOutboundOrder(RecentDispatchedCode);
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
                _dialogs.ShowWarning("未找到单据", $"未查询到单号 {RecentDispatchedCode}，请前往出库单列表刷新查看。");
                return;
            }
            var materials = await _apiClient.GetOutboundMaterialsAsync(order.Code);
            var companyTitle = DeliveryPrintTitleResolver.Resolve(order, _session.CompanyName);
            doc = new DeliveryPrintDocument(order, materials, companyTitle);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("加载送货单失败", ApiErrorFormatter.Format(ex));
        }
        finally
        {
            IsBusy = false;
        }

        if (doc is not null)
        {
            _dialogs.ShowDeliveryPrintPreview(doc);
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
                _dialogs.ShowWarning("未找到单据", $"未查询到单号 {RecentDispatchedCode}。");
                return;
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("加载二维码失败", ApiErrorFormatter.Format(ex));
        }
        finally
        {
            IsBusy = false;
        }

        // 释放 IsBusy 后再弹出二维码模态窗，避免弹窗内点击「打印送货单」被 IsBusy 守卫拦截
        if (order is not null)
        {
            _dialogs.ShowOrderQrCode(order, onPrintRequested: () => _ = PrintRecentDispatchAsync());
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

    [RelayCommand]
    private Task CheckUpdateAsync() => _onCheckUpdateAsync();
}
