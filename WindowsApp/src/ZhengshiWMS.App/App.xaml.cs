using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.App.Views;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Core.Storage;
using ZhengshiWMS.Infrastructure.Diagnostics;
using ZhengshiWMS.Infrastructure.Process;
using ZhengshiWMS.Infrastructure.Storage;

namespace ZhengshiWMS.App;

public partial class App : Application
{
    private SingleInstanceGuard? _singleInstance;
    private ServiceProvider? _services;
    private IRedactedLogger? _logger;
    private Window? _activeWindow;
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
                    "正时 WMS 客户端已经在当前 Windows 会话中运行，但未能自动前置窗口，请从任务栏切换。",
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
        WireGlobalExceptionHandlers();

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
            _services?.Dispose();
            _singleInstance?.Dispose();
            Shutdown(0);
        }
    }

    private static ServiceProvider BuildServiceProvider()
    {
        var sc = new ServiceCollection();
        sc.AddSingleton<IRedactedLogger>(_ => new RedactedFileLogger());
        sc.AddSingleton<IAppConfigStore>(_ => new JsonAppConfigStore());
        sc.AddSingleton<ISessionStore>(_ => new DpapiSessionStore());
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
                var loginVm = new LoginViewModel(sessionManager, loginNotice);
                loginNotice = null;
                var loginWindow = new LoginWindow(loginVm);
                _activeWindow = loginWindow;
                MainWindow = loginWindow;

                var ok = loginWindow.ShowDialog() == true;
                if (!ok || loginWindow.AuthenticatedSession is null)
                {
                    return;
                }
                session = loginWindow.AuthenticatedSession;
            }

            using var mainVm = new MainViewModel(session, sessionManager, apiClient, workflowService, dialogService);
            var mainWindow = new MainWindow(mainVm, sessionManager);
            var loggedOutOrExpired = false;

            void OnSessionExpired()
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (loggedOutOrExpired) return;
                    loggedOutOrExpired = true;
                    loginNotice = "登录状态已过期或被注销，请重新登录。";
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

            sessionManager.SessionExpired += OnSessionExpired;
            try
            {
                _activeWindow = mainWindow;
                MainWindow = mainWindow;
                mainWindow.ShowDialog();
            }
            finally
            {
                sessionManager.SessionExpired -= OnSessionExpired;
            }

            if (!loggedOutOrExpired)
            {
                return;
            }
        }
    }

    private void ActivateCurrentWindow()
    {
        var w = _activeWindow ?? MainWindow;
        if (w is null) return;
        if (w.WindowState == WindowState.Minimized)
        {
            w.WindowState = WindowState.Normal;
        }
        w.Show();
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
            Shutdown(1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                _logger?.RecordIncident("AppDomain", ex);
            }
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
