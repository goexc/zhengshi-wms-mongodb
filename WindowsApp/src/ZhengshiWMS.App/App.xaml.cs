using System.Net.Http;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.App.Views;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Core.Storage;
using ZhengshiWMS.Infrastructure.Desktop;
using ZhengshiWMS.Infrastructure.Diagnostics;
using ZhengshiWMS.Infrastructure.Export;
using ZhengshiWMS.Infrastructure.Files;
using ZhengshiWMS.Infrastructure.Process;
using ZhengshiWMS.Infrastructure.Storage;
using ZhengshiWMS.Infrastructure.Tray;

namespace ZhengshiWMS.App;

public partial class App : Application
{
    private SingleInstanceGuard? _singleInstance;
    private ServiceProvider? _services;
    private IRedactedLogger? _logger;
    private ITrayIconService? _trayIcon;
    private Window? _activeWindow;
    private MainViewModel? _activeMainVm;
    private bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = SingleInstanceGuard.Acquire();
        if (!_singleInstance.IsPrimary)
        {
            if (!_singleInstance.TrySignalPrimary())
            {
                MessageBox.Show(
                    "正时 WMS 客户端已经在后台运行，请点击任务栏右下角托盘图标打开窗口。",
                    "正时 WMS",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            Shutdown(0);
            return;
        }

        _singleInstance.ActivateRequested += () =>
        {
            Dispatcher.BeginInvoke(() => ActivateCurrentWindow());
        };

        _services = BuildServiceProvider();
        _logger = _services.GetRequiredService<IRedactedLogger>();
        _trayIcon = _services.GetRequiredService<ITrayIconService>();
        InitializeTrayIcon();
        WireGlobalExceptionHandlers();

        SessionEnding += (_, _) =>
        {
            // Windows 关机或注销时直接放行关闭，不阻拦系统关机
            Dispatcher.Invoke(() => RequestExitApplication(skipConfirm: true));
        };

        try
        {
            await RunApplicationLoopAsync();
        }
        catch (Exception ex)
        {
            HandleFatalException("AppLoop", ex);
        }
        finally
        {
            _exiting = true;
            _services?.GetService<IAttachmentFileService>()?.CleanupPreviewCache();
            _trayIcon?.Dispose();
            _services?.Dispose();
            _singleInstance?.Dispose();
            Shutdown(0);
        }
    }

    private void InitializeTrayIcon()
    {
        if (_trayIcon is null) return;
        _trayIcon.Initialize();

        _trayIcon.OpenWindowRequested += () =>
            Dispatcher.BeginInvoke(() => ActivateCurrentWindow());

        _trayIcon.OpenFastDispatchRequested += () =>
            Dispatcher.BeginInvoke(() =>
            {
                ActivateCurrentWindow();
                _activeMainVm?.Navigate(NavSection.FastDispatch);
            });

        _trayIcon.OpenFastReceiptRequested += () =>
            Dispatcher.BeginInvoke(() =>
            {
                ActivateCurrentWindow();
                _activeMainVm?.Navigate(NavSection.FastReceipt);
            });

        _trayIcon.LogoutRequested += () =>
            Dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    ActivateCurrentWindow();
                    if (_activeMainVm is not null && _activeMainVm.LogoutCommand.CanExecute(null))
                    {
                        await _activeMainVm.LogoutCommand.ExecuteAsync(null);
                    }
                }
                catch (Exception ex)
                {
                    _logger?.Error("托盘触发退出登录失败", ex);
                }
            });

        _trayIcon.ExitApplicationRequested += () =>
            Dispatcher.BeginInvoke(() => RequestExitApplication(skipConfirm: false));
    }

    private void RequestExitApplication(bool skipConfirm)
    {
        if (_activeWindow is MainWindow mainWin)
        {
            if (mainWin.RequestRealExit(skipConfirm))
            {
                _exiting = true;
            }
            return;
        }

        _exiting = true;
        _activeWindow?.Close();
    }

    private static ServiceProvider BuildServiceProvider()
    {
        var sc = new ServiceCollection();
        sc.AddSingleton<IRedactedLogger>(_ => new RedactedFileLogger());
        sc.AddSingleton<IAppConfigStore>(_ => new JsonAppConfigStore());
        sc.AddSingleton<ISessionStore>(_ => new DpapiSessionStore());
        sc.AddSingleton<ITrayIconService, TrayIconService>();
        sc.AddSingleton(_ => new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = System.Net.DecompressionMethods.All
        })
        {
            Timeout = Timeout.InfiniteTimeSpan // 超时统一由 WmsApiClient 分级控制
        });
        sc.AddSingleton<IWmsApiClient>(sp =>
            new WmsApiClient(
                sp.GetRequiredService<HttpClient>(),
                sp.GetRequiredService<IRedactedLogger>()));
        sc.AddSingleton<IAuthApiClient>(sp => sp.GetRequiredService<IWmsApiClient>());
        sc.AddSingleton<IMasterDataApiClient>(sp => sp.GetRequiredService<IWmsApiClient>());
        sc.AddSingleton<IMaterialApiClient>(sp => sp.GetRequiredService<IWmsApiClient>());
        sc.AddSingleton<IPlanApiClient>(sp => sp.GetRequiredService<IWmsApiClient>());
        sc.AddSingleton<IAclApiClient>(sp => sp.GetRequiredService<IWmsApiClient>());
        sc.AddSingleton<IOutboundApiClient>(sp => sp.GetRequiredService<IWmsApiClient>());
        sc.AddSingleton<IInboundApiClient>(sp => sp.GetRequiredService<IWmsApiClient>());
        sc.AddSingleton<IPartnerApiClient>(sp => sp.GetRequiredService<IWmsApiClient>());
        sc.AddSingleton<IFinanceApiClient>(sp => sp.GetRequiredService<IWmsApiClient>());
        sc.AddSingleton<IMediaApiClient>(sp => sp.GetRequiredService<IWmsApiClient>());
        sc.AddSingleton<IExcelReportExporter, ClosedXmlReportExporter>();
        sc.AddSingleton<IAppUpdateService, AppUpdateService>();
        sc.AddSingleton<IAttachmentFileService, AttachmentFileService>();
        sc.AddSingleton<IClipboardService, WpfClipboardService>();
        sc.AddSingleton<SessionManager>();
        sc.AddSingleton<OutboundWorkflowService>();
        sc.AddSingleton<IDialogService, WpfDialogService>();
        return sc.BuildServiceProvider();
    }

    private async Task RunApplicationLoopAsync()
    {
        var sessionManager = _services!.GetRequiredService<SessionManager>();
        var apiClient = _services!.GetRequiredService<IWmsApiClient>();
        var workflowService = _services!.GetRequiredService<OutboundWorkflowService>();
        var dialogService = _services!.GetRequiredService<IDialogService>();
        var updateService = _services!.GetRequiredService<IAppUpdateService>();
        var attachmentFileService = _services!.GetRequiredService<IAttachmentFileService>();
        var excelExporter = _services!.GetRequiredService<IExcelReportExporter>();
        var clipboardService = _services!.GetRequiredService<IClipboardService>();

        string? loginNotice = null;
        var allowAutoRestore = true;

        while (!_exiting)
        {
            UserSession? session = null;

            if (allowAutoRestore)
            {
                allowAutoRestore = false;
                while (true)
                {
                    var restore = await sessionManager.TryRestoreAsync();
                    if (restore.Status == SessionRestoreStatus.Restored && restore.Session is not null)
                    {
                        session = restore.Session;
                        break;
                    }

                    if (restore.Status == SessionRestoreStatus.NetworkError)
                    {
                        var retry = MessageBox.Show(
                            $"{restore.ErrorMessage}\r\n\r\n选择「是」重新连接验证，选择「否」清除本地缓存并重新登录。",
                            "无法验证缓存登录状态",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Warning);
                        if (retry == MessageBoxResult.Yes)
                        {
                            continue;
                        }
                        sessionManager.ClearLocalSession();
                    }
                    else if (restore.Status == SessionRestoreStatus.Invalidated)
                    {
                        loginNotice = restore.ErrorMessage;
                    }
                    break;
                }
            }

            if (session is null)
            {
                _trayIcon?.UpdateState(new TrayMenuState(false, string.Empty, string.Empty, false, false));
                var loginVm = new LoginViewModel(sessionManager, loginNotice);
                loginNotice = null;
                var loginWindow = new LoginWindow(loginVm);
                _activeWindow = loginWindow;
                _activeMainVm = null;
                MainWindow = loginWindow;

                var ok = loginWindow.ShowDialog() == true;
                if (!ok || loginWindow.AuthenticatedSession is null || _exiting)
                {
                    return;
                }
                session = loginWindow.AuthenticatedSession;
            }

            using var mainVm = new MainViewModel(
                session,
                sessionManager,
                apiClient,
                workflowService,
                dialogService,
                updateService,
                attachmentFileService,
                excelExporter,
                clipboardService);
            var mainWindow = new MainWindow(mainVm, sessionManager);
            var loggedOutOrExpired = false;

            _trayIcon?.UpdateState(new TrayMenuState(
                IsLoggedIn: true,
                UserDisplayName: mainVm.UserDisplayName,
                EnvironmentLabel: mainVm.EnvironmentBadge,
                CanDispatch: mainVm.CanDispatch,
                CanFastReceipt: mainVm.CanFastOutbound));

            mainWindow.HiddenToTray += () => _trayIcon?.ShowMinimizedNoticeOnce();

            void OnSessionExpired()
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (loggedOutOrExpired || _exiting) return;
                    loggedOutOrExpired = true;
                    attachmentFileService.CleanupPreviewCache();
                    loginNotice = "登录状态已过期或被注销，请重新登录。";
                    mainWindow.RestoreFromTray();
                    MessageBox.Show(mainWindow, "当前登录凭证已失效，系统将安全返回登录窗口。", "登录已过期", MessageBoxButton.OK, MessageBoxImage.Warning);
                    mainWindow.CloseWithoutPrompt();
                });
            }

            mainVm.LoggedOut += () =>
            {
                loggedOutOrExpired = true;
                loginNotice = "您已安全退出登录。";
                mainWindow.CloseWithoutPrompt();
            };

            var closedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mainWindow.Closed += (_, _) => closedTcs.TrySetResult();

            sessionManager.SessionExpired += OnSessionExpired;
            try
            {
                _activeWindow = mainWindow;
                _activeMainVm = mainVm;
                MainWindow = mainWindow;
                // 必须使用非模态 Show() + 等待 Closed；若用 ShowDialog()，Hide() 收起到托盘时会立即结束 ShowDialog() 导致程序退出！
                mainWindow.Show();
                await closedTcs.Task;
            }
            finally
            {
                sessionManager.SessionExpired -= OnSessionExpired;
                _activeMainVm = null;
            }

            if (!loggedOutOrExpired || _exiting)
            {
                return;
            }
        }
    }

    private void ActivateCurrentWindow()
    {
        if (_activeWindow is MainWindow mainWin)
        {
            mainWin.RestoreFromTray();
            return;
        }

        var w = _activeWindow ?? MainWindow;
        if (w is null) return;
        w.ShowInTaskbar = true;
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        w.Topmost = true;
        w.Topmost = false;
        w.Focus();
    }

    private void WireGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            HandleFatalException("UIThread", args.Exception);
            args.Handled = true;
            _trayIcon?.Dispose();
            Shutdown(1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                _logger?.RecordIncident("AppDomain", ex);
            }
            _trayIcon?.Dispose();
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _logger?.RecordIncident("BackgroundTask", args.Exception);
            args.SetObserved();
        };
    }

    private void HandleFatalException(string source, Exception ex)
    {
        var incidentId = _logger?.RecordIncident(source, ex) ?? "UNKNOWN";
        var logPath = _logger?.LogFilePath ?? string.Empty;
        var msg = $"客户端发生未处理异常，为防止重复业务操作已中止当前会话。\r\n\r\n故障编号：{incidentId}";
        if (!string.IsNullOrEmpty(logPath))
        {
            msg += $"\r\n脱敏日志：{logPath}";
        }
        MessageBox.Show(msg, "正时 WMS · 客户端异常", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
