using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Core.Storage;
using ZhengshiWMS.Linux.App.Services;
using ZhengshiWMS.Linux.App.ViewModels;
using ZhengshiWMS.Linux.App.Views;
using ZhengshiWMS.Linux.Infrastructure.Diagnostics;
using ZhengshiWMS.Linux.Infrastructure.Export;
using ZhengshiWMS.Linux.Infrastructure.Files;
using ZhengshiWMS.Linux.Infrastructure.Process;
using ZhengshiWMS.Linux.Infrastructure.Storage;
using ZhengshiWMS.Linux.Infrastructure.SystemInfo;

namespace ZhengshiWMS.Linux.App;

public sealed record AppLaunchOptions(
    DisplayBackendDecision BackendDecision,
    bool DiagnosticsMode = false,
    int? SmokeSeconds = null,
    string? ScreenshotPath = null);

public partial class App : Application
{
    private ServiceProvider? _services;
    private LinuxSingleInstanceGuard? _singleInstance;
    private IRedactedLogger? _logger;
    private TrayIcon? _trayIcon;
    private NativeMenuItem? _trayOpenItem;
    private NativeMenuItem? _trayDispatchItem;
    private NativeMenuItem? _trayFastReceiptItem;
    private NativeMenuItem? _trayLogoutItem;
    private Window? _activeWindow;
    private MainViewModel? _activeMainVm;
    private bool _trayHostAvailable;
    private bool _exiting;

    public static AppLaunchOptions LaunchOptions { get; set; } = new(
        new DisplayBackendDecision(DisplayBackendChoice.X11, "默认", false, false));

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            _singleInstance = LinuxSingleInstanceGuard.Acquire();
            if (!_singleInstance.IsPrimary)
            {
                _singleInstance.TrySignalPrimary();
                _singleInstance.Dispose();
                desktop.Shutdown(0);
                return;
            }

            _services = BuildServiceProvider();
            _logger = _services.GetRequiredService<IRedactedLogger>();
            _logger.Info($"正时 WMS Linux 客户端启动（Backend={LaunchOptions.BackendDecision.Selected}, Diagnostics={LaunchOptions.DiagnosticsMode}）");

            var envSnapshot = LinuxDesktopEnvironment.Probe();
            _trayHostAvailable = envSnapshot.HasStatusNotifierWatcher;

            _singleInstance.ActivateRequested += () => Dispatcher.UIThread.Post(ActivateCurrentWindow);

            if (_trayHostAvailable)
            {
                InitializeTrayIcon(desktop);
            }

            desktop.Exit += (_, _) => CleanupResources();

            if (LaunchOptions.DiagnosticsMode)
            {
                RunDiagnosticsMode(desktop, envSnapshot);
            }
            else
            {
                _ = RunApplicationLoopAsync(desktop);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void RunDiagnosticsMode(IClassicDesktopStyleApplicationLifetime desktop, LinuxEnvironmentSnapshot envSnapshot)
    {
        var sp = _services!;
        var vm = new Phase0DiagnosticsViewModel(
            envSnapshot,
            LaunchOptions.BackendDecision,
            sp.GetRequiredService<HttpClient>(),
            sp.GetRequiredService<LinuxSessionStore>(),
            sp.GetRequiredService<IExcelReportExporter>(),
            _logger!);

        var win = new Phase0DiagnosticsWindow(vm);
        _activeWindow = win;
        desktop.MainWindow = win;
        win.Closed += (_, _) => ShutdownCleanly(desktop);
        win.Show();

        if (LaunchOptions.SmokeSeconds is > 0)
        {
            ScheduleSmokeExit(desktop, win, LaunchOptions.SmokeSeconds.Value, LaunchOptions.ScreenshotPath);
        }
    }

    private async Task RunApplicationLoopAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var sp = _services!;
        var sessionManager = sp.GetRequiredService<SessionManager>();
        var apiClient = sp.GetRequiredService<IWmsApiClient>();
        var workflowService = sp.GetRequiredService<OutboundWorkflowService>();
        var excelExporter = sp.GetRequiredService<IExcelReportExporter>();
        var clipboard = sp.GetRequiredService<IClipboardService>();
        var dialogs = sp.GetRequiredService<ILinuxDialogService>();
        var attachmentFileService = sp.GetRequiredService<IAttachmentFileService>();

        string? loginNotice = null;
        var allowAutoRestore = LaunchOptions.SmokeSeconds is not > 0;

        try
        {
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
                            var retry = await dialogs.ConfirmAsync(
                                "无法验证缓存登录状态",
                                $"{restore.ErrorMessage}\n\n点「确认」重试在线验证，点「取消」清除本地缓存并重新登录。",
                                warning: true);
                            if (retry) continue;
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
                    UpdateTrayState(loggedIn: false, canDispatch: false, canFastReceipt: false);
                    var loginVm = new LoginViewModel(sessionManager, loginNotice);
                    loginNotice = null;
                    var loginWin = new LoginWindow(loginVm);
                    _activeWindow = loginWin;
                    _activeMainVm = null;
                    desktop.MainWindow = loginWin;

                    var loginTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    loginWin.Closed += (_, _) => loginTcs.TrySetResult(loginWin.AuthenticatedSession is not null);
                    loginWin.Show();

                    if (LaunchOptions.SmokeSeconds is > 0)
                    {
                        ScheduleSmokeExit(desktop, loginWin, LaunchOptions.SmokeSeconds.Value, LaunchOptions.ScreenshotPath);
                    }

                    var ok = await loginTcs.Task;
                    if (!ok || loginWin.AuthenticatedSession is null || _exiting)
                    {
                        break;
                    }
                    session = loginWin.AuthenticatedSession;
                }

                using var mainVm = new MainViewModel(session, sessionManager, apiClient, workflowService, excelExporter, clipboard, dialogs);
                var mainWin = new MainWindow(mainVm, allowMinimizeToTray: _trayHostAvailable);
                var loggedOutOrExpired = false;

                UpdateTrayState(loggedIn: true, canDispatch: mainVm.CanDispatch, canFastReceipt: mainVm.CanFastOutbound);

                void OnSessionExpired()
                {
                    Dispatcher.UIThread.Post(async () =>
                    {
                        if (loggedOutOrExpired || _exiting) return;
                        loggedOutOrExpired = true;
                        attachmentFileService.CleanupPreviewCache();
                        loginNotice = "登录状态已过期或被注销，请重新登录。";
                        mainWin.RestoreFromTray();
                        await dialogs.ShowWarningAsync("登录已过期", "当前登录凭证已失效，系统将安全返回登录窗口。");
                        mainWin.CloseWithoutPrompt();
                    });
                }

                mainVm.LoggedOut += () =>
                {
                    loggedOutOrExpired = true;
                    loginNotice = "您已安全退出登录。";
                    mainWin.CloseWithoutPrompt();
                };

                var closedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                mainWin.Closed += (_, _) => closedTcs.TrySetResult();

                sessionManager.SessionExpired += OnSessionExpired;
                try
                {
                    _activeWindow = mainWin;
                    _activeMainVm = mainVm;
                    desktop.MainWindow = mainWin;
                    mainWin.Show();
                    await closedTcs.Task;
                }
                finally
                {
                    sessionManager.SessionExpired -= OnSessionExpired;
                    _activeMainVm = null;
                }

                if (!loggedOutOrExpired || _exiting)
                {
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            var incidentId = _logger?.RecordIncident("AppLoop", ex) ?? "UNKNOWN";
            await dialogs.ShowErrorAsync("客户端异常", $"发生未处理异常（故障号 {incidentId}）：\n{ex.Message}");
        }
        finally
        {
            _exiting = true;
            ShutdownCleanly(desktop);
        }
    }

    private void InitializeTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        try
        {
            var menu = new NativeMenu();
            _trayOpenItem = new NativeMenuItem("打开正时 WMS 窗口");
            _trayOpenItem.Click += (_, _) => ActivateCurrentWindow();

            _trayDispatchItem = new NativeMenuItem("极速开单（无价送货单）") { IsVisible = false };
            _trayDispatchItem.Click += (_, _) =>
            {
                ActivateCurrentWindow();
                _activeMainVm?.Navigate(NavSection.FastDispatch);
            };

            _trayFastReceiptItem = new NativeMenuItem("极速签收（手写补录）") { IsVisible = false };
            _trayFastReceiptItem.Click += (_, _) =>
            {
                ActivateCurrentWindow();
                _activeMainVm?.Navigate(NavSection.FastReceipt);
            };

            _trayLogoutItem = new NativeMenuItem("退出登录（切换账号）") { IsVisible = false };
            _trayLogoutItem.Click += (_, _) =>
            {
                ActivateCurrentWindow();
                if (_activeMainVm is not null && _activeMainVm.LogoutCommand.CanExecute(null))
                {
                    _ = _activeMainVm.LogoutCommand.ExecuteAsync(null);
                }
            };

            var exitItem = new NativeMenuItem("彻底退出程序");
            exitItem.Click += (_, _) =>
            {
                _exiting = true;
                if (_activeWindow is MainWindow mw) mw.CloseWithoutPrompt();
                else _activeWindow?.Close();
                ShutdownCleanly(desktop);
            };

            menu.Items.Add(_trayOpenItem);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(_trayDispatchItem);
            menu.Items.Add(_trayFastReceiptItem);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(_trayLogoutItem);
            menu.Items.Add(exitItem);

            WindowIcon? icon = null;
            var logoUri = new Uri("avares://zhengshi-wms/Assets/logo.png");
            if (AssetLoader.Exists(logoUri))
            {
                using var stream = AssetLoader.Open(logoUri);
                icon = new WindowIcon(stream);
            }

            _trayIcon = new TrayIcon
            {
                ToolTipText = "正时 WMS Linux 客户端",
                Menu = menu,
                Icon = icon,
                IsVisible = true
            };
            _trayIcon.Clicked += (_, _) => ActivateCurrentWindow();
            TrayIcon.SetIcons(this, [_trayIcon]);
        }
        catch (Exception ex)
        {
            _trayHostAvailable = false;
            _logger?.Warn($"系统托盘注册失败，已降级为普通关闭：{ex.Message}");
        }
    }

    private void UpdateTrayState(bool loggedIn, bool canDispatch, bool canFastReceipt)
    {
        if (_trayOpenItem is not null)
        {
            _trayOpenItem.Header = loggedIn ? "打开正时 WMS 主界面" : "打开正时 WMS 登录窗口";
        }
        if (_trayDispatchItem is not null) _trayDispatchItem.IsVisible = loggedIn && canDispatch;
        if (_trayFastReceiptItem is not null) _trayFastReceiptItem.IsVisible = loggedIn && canFastReceipt;
        if (_trayLogoutItem is not null) _trayLogoutItem.IsVisible = loggedIn;
    }

    private void ActivateCurrentWindow()
    {
        if (_activeWindow is MainWindow mw)
        {
            mw.RestoreFromTray();
            return;
        }
        if (_activeWindow is null) return;
        if (!_activeWindow.IsVisible) _activeWindow.Show();
        if (_activeWindow.WindowState == WindowState.Minimized) _activeWindow.WindowState = WindowState.Normal;
        _activeWindow.Activate();
    }

    private void ScheduleSmokeExit(IClassicDesktopStyleApplicationLifetime desktop, Window window, int smokeSeconds, string? screenshotPath)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(600, smokeSeconds * 500)));
                if (!string.IsNullOrWhiteSpace(screenshotPath))
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        try
                        {
                            var size = window.ClientSize;
                            var w = Math.Max(1, (int)Math.Round(size.Width));
                            var h = Math.Max(1, (int)Math.Round(size.Height));
                            var dir = Path.GetDirectoryName(screenshotPath);
                            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                            using var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
                            rtb.Render(window);
                            using var fs = File.Create(screenshotPath);
                            rtb.Save(fs, PngBitmapEncoderOptions.Default);
                            Console.WriteLine($"SMOKE_SCREENSHOT_SAVED={screenshotPath} ({w}x{h})");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"SMOKE_SCREENSHOT_ERROR={ex.Message}");
                        }
                    });
                }

                await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(400, smokeSeconds * 500)));
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    var handle = TopLevel.GetTopLevel(window)?.TryGetPlatformHandle()?.HandleDescriptor ?? "Unknown";
                    Console.WriteLine($"SMOKE_OK window={window.GetType().Name} backend={LaunchOptions.BackendDecision.Selected} handle={handle} size={(int)window.ClientSize.Width}x{(int)window.ClientSize.Height} tray={_trayHostAvailable}");
                    _exiting = true;
                    window.Close();
                    ShutdownCleanly(desktop);
                });
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"SMOKE_FAIL={ex}");
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _exiting = true;
                    desktop.Shutdown(2);
                });
            }
        });
    }

    private void ShutdownCleanly(IClassicDesktopStyleApplicationLifetime desktop)
    {
        CleanupResources();
        desktop.Shutdown(0);
    }

    private void CleanupResources()
    {
        try
        {
            if (_trayIcon is not null)
            {
                _trayIcon.IsVisible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
        }
        catch { }

        try { _services?.GetService<IAttachmentFileService>()?.CleanupPreviewCache(); } catch { }
        try { _services?.Dispose(); } catch { }
        _services = null;
        try { _singleInstance?.Dispose(); } catch { }
        _singleInstance = null;
    }

    private ServiceProvider BuildServiceProvider()
    {
        var sc = new ServiceCollection();
        sc.AddSingleton<IRedactedLogger>(_ => new LinuxRedactedLogger());
        sc.AddSingleton<IAppConfigStore>(_ => new LinuxJsonAppConfigStore());
        sc.AddSingleton<LinuxSessionStore>();
        sc.AddSingleton<ISessionStore>(sp => sp.GetRequiredService<LinuxSessionStore>());
        sc.AddSingleton(_ => new HttpClient(new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        });
        sc.AddSingleton<IWmsApiClient>(sp =>
            new WmsApiClient(
                sp.GetRequiredService<HttpClient>(),
                sp.GetRequiredService<IRedactedLogger>()));
        sc.AddSingleton<IExcelReportExporter, LinuxExcelReportExporter>();
        sc.AddSingleton<IAttachmentFileService, LinuxAttachmentFileService>();
        sc.AddSingleton<IClipboardService>(_ => new AvaloniaClipboardService(() => _activeWindow));
        sc.AddSingleton<SessionManager>();
        sc.AddSingleton<OutboundWorkflowService>();
        sc.AddSingleton<ILinuxDialogService>(sp => new AvaloniaDialogService(
            () => _activeWindow,
            sp.GetRequiredService<IWmsApiClient>(),
            sp.GetRequiredService<SessionManager>(),
            sp.GetRequiredService<IAttachmentFileService>(),
            sp.GetRequiredService<IClipboardService>(),
            sp.GetRequiredService<HttpClient>(),
            sp.GetRequiredService<LinuxSessionStore>(),
            sp.GetRequiredService<IExcelReportExporter>(),
            sp.GetRequiredService<IRedactedLogger>()));
        return sc.BuildServiceProvider();
    }
}
