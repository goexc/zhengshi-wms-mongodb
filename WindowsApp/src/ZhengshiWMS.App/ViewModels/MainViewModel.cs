using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.ViewModels;

public enum NavSection
{
    OutboundList,
    FastDispatch,
    FastReceipt
}

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly SessionManager _sessionManager;
    private readonly IDialogService _dialogs;

    [ObservableProperty] private NavSection _activeSection = NavSection.OutboundList;
    [ObservableProperty] private ObservableObject _currentViewModel;
    [ObservableProperty] private string _statusBanner = "已就绪 · 点右上角「×」将收起到右下角托盘常驻，右键托盘图标可彻底退出";
    [ObservableProperty] private bool _isStatusError;
    [ObservableProperty] private bool _isLoggingOut;

    public UserSession Session { get; }
    public OutboundListViewModel OutboundListVm { get; }
    public FastDispatchViewModel FastDispatchVm { get; }
    public FastReceiptViewModel FastReceiptVm { get; }

    public bool CanDispatch { get; }
    public bool CanReceipt { get; }
    public bool CanFastOutbound { get; }
    public bool IsProductionEnv { get; }
    public string EnvironmentBadge { get; }
    public string VersionText => $"v{ClientConstants.AppVersion}";

    public string UserDisplayName => Session.DisplayName;
    public string UserMetaLine => string.IsNullOrWhiteSpace(Session.DepartmentName)
        ? Session.Mobile
        : $"{Session.DepartmentName} · {Session.Mobile}";
    public string CompanyName => string.IsNullOrWhiteSpace(Session.CompanyName) ? "正时 WMS" : Session.CompanyName;

    public bool IsOutboundListActive => ActiveSection == NavSection.OutboundList;
    public bool IsFastDispatchActive => ActiveSection == NavSection.FastDispatch;
    public bool IsFastReceiptActive => ActiveSection == NavSection.FastReceipt;

    public event Action? LoggedOut;

    public MainViewModel(
        UserSession session,
        SessionManager sessionManager,
        IWmsApiClient apiClient,
        OutboundWorkflowService workflowService,
        IDialogService dialogs)
    {
        Session = session;
        _sessionManager = sessionManager;
        _dialogs = dialogs;

        var buttons = session.Permissions.Buttons;
        CanDispatch = PermissionChecker.CanDispatchOutbound(buttons);
        CanReceipt = PermissionChecker.CanReceiptOutbound(buttons);
        CanFastOutbound = PermissionChecker.CanFastOutbound(buttons);

        IsProductionEnv = string.Equals(
            session.ApiBaseUrl.Trim().TrimEnd('/'),
            ClientConstants.DefaultApiBaseUrl,
            StringComparison.OrdinalIgnoreCase);
        EnvironmentBadge = IsProductionEnv ? "生产环境" : "测试环境";

        OutboundListVm = new OutboundListViewModel(
            apiClient,
            session,
            dialogs,
            onOpenNewDispatch: OpenNewDispatch,
            onOpenEditDispatch: OpenEditDispatch,
            onOpenFastReceipt: OpenFastReceipt,
            onNotify: Notify);

        FastDispatchVm = new FastDispatchViewModel(
            apiClient,
            session,
            dialogs,
            onSaved: code =>
            {
                Notify($"送货单 {code} 已保存（状态：已出库/待签收）");
                Navigate(NavSection.OutboundList);
                _ = OutboundListVm.RefreshAsync();
            },
            onCancelled: () => Navigate(NavSection.OutboundList),
            onNotify: Notify);

        FastReceiptVm = new FastReceiptViewModel(
            apiClient,
            workflowService,
            dialogs,
            onSubmitted: code =>
            {
                Notify($"极速签收 {code} 已完成并核验入账");
                _ = OutboundListVm.RefreshAsync();
            },
            onNotify: Notify);

        _currentViewModel = OutboundListVm;
    }

    public async Task InitializeAsync()
    {
        await OutboundListVm.InitializeAsync();
    }

    partial void OnActiveSectionChanged(NavSection value)
    {
        OnPropertyChanged(nameof(IsOutboundListActive));
        OnPropertyChanged(nameof(IsFastDispatchActive));
        OnPropertyChanged(nameof(IsFastReceiptActive));
    }

    [RelayCommand]
    public void Navigate(NavSection section)
    {
        if (section == NavSection.FastDispatch && !CanDispatch)
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有极速开单权限。");
            return;
        }
        if (section == NavSection.FastReceipt && !CanFastOutbound)
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有极速签收（含价格补录）权限。");
            return;
        }

        ActiveSection = section;
        CurrentViewModel = section switch
        {
            NavSection.FastDispatch => FastDispatchVm,
            NavSection.FastReceipt => FastReceiptVm,
            _ => OutboundListVm
        };

        if (section == NavSection.FastDispatch)
        {
            _ = FastDispatchVm.EnsureCustomersLoadedAsync();
        }
        else if (section == NavSection.FastReceipt)
        {
            _ = FastReceiptVm.EnsureCustomersLoadedAsync();
        }
    }

    [RelayCommand]
    public void OpenNewDispatch()
    {
        if (!CanDispatch)
        {
            _dialogs.ShowWarning("没有权限", "当前账号没有极速开单权限。");
            return;
        }
        if (FastDispatchVm.IsDirty && !_dialogs.Confirm("放弃当前草稿", "极速开单页存在未保存内容，是否清空并新建送货单？", warning: true))
        {
            Navigate(NavSection.FastDispatch);
            return;
        }
        FastDispatchVm.StartCreate();
        Navigate(NavSection.FastDispatch);
    }

    public void OpenEditDispatch(OutboundOrderItem order)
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
        if (FastDispatchVm.IsDirty && !_dialogs.Confirm("放弃当前草稿", "极速开单页存在未保存内容，是否放弃并载入所选送货单？", warning: true))
        {
            Navigate(NavSection.FastDispatch);
            return;
        }
        Navigate(NavSection.FastDispatch);
        _ = FastDispatchVm.StartEditAsync(order);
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

    [RelayCommand]
    private async Task RefreshCurrentAsync()
    {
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

    public bool HasUnsavedWork => FastDispatchVm.IsDirty || FastReceiptVm.IsDirty;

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
        OutboundListVm.Dispose();
        FastDispatchVm.Dispose();
        FastReceiptVm.Dispose();
    }
}
