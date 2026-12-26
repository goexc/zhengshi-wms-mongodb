using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using Wpf.Ui.Markup;
using Xunit;

namespace ZhengshiWMS.Tests;

[CollectionDefinition(Name)]
public sealed class WpfStaCollection : ICollectionFixture<WpfStaFixture>
{
    public const string Name = "WpfSta";
}

/// <summary>
/// 共享唯一 STA 线程与测试专用 WPF Application 实例：
/// 仅加载应用资源字典（主题与样式），不触发 ZhengshiWMS.App.OnStartup，
/// 避免测试进程与本机正在托盘运行的客户端单实例互斥冲突或触发 Shutdown(0)。
/// </summary>
public sealed class WpfStaFixture : IDisposable
{
    private readonly Thread _staThread;
    private readonly Dispatcher _dispatcher;
    private bool _disposed;

    public WpfStaFixture()
    {
        Dispatcher? created = null;
        Exception? initError = null;
        using var ready = new ManualResetEventSlim(false);

        _staThread = new Thread(() =>
        {
            try
            {
                created = Dispatcher.CurrentDispatcher;
                if (Application.Current is null)
                {
                    var app = new Application
                    {
                        ShutdownMode = ShutdownMode.OnExplicitShutdown
                    };
                    var merged = app.Resources.MergedDictionaries;
                    merged.Add(new ThemesDictionary { Theme = Wpf.Ui.Appearance.ApplicationTheme.Light });
                    merged.Add(new ControlsDictionary());
                    merged.Add(new ResourceDictionary
                    {
                        Source = new Uri("pack://application:,,,/ZhengshiWMS;component/Styles/AppTheme.xaml", UriKind.Absolute)
                    });
                    merged.Add(new ResourceDictionary
                    {
                        Source = new Uri("pack://application:,,,/ZhengshiWMS;component/Styles/DenseWorkspace.xaml", UriKind.Absolute)
                    });
                    merged.Add(new ResourceDictionary
                    {
                        Source = new Uri("pack://application:,,,/ZhengshiWMS;component/Styles/VoucherStyles.xaml", UriKind.Absolute)
                    });
                }
            }
            catch (Exception ex)
            {
                initError = ex;
            }
            finally
            {
                ready.Set();
            }

            if (initError is null)
            {
                Dispatcher.Run();
            }
        });
        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.IsBackground = true;
        _staThread.Start();
        ready.Wait();

        if (initError is not null)
        {
            ExceptionDispatchInfo.Capture(initError).Throw();
        }
        _dispatcher = created!;
    }

    public void Run(Action action)
    {
        Exception? failure = null;
        _dispatcher.Invoke(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    public static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _dispatcher.InvokeShutdown();
        _staThread.Join(TimeSpan.FromSeconds(5));
    }
}
