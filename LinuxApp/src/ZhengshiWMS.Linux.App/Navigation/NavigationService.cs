using CommunityToolkit.Mvvm.ComponentModel;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Linux.App.Navigation;

public sealed record NavigationChangedEventArgs(
    string RoutePath,
    string GroupTitle,
    string PageTitle,
    ObservableObject ViewModel);

/// <summary>
/// 统一异步路由导航引擎：支持 KeepAlive 草稿保活、DisposeOnLeave 释放与未保存离开拦截。
/// </summary>
public sealed class NavigationService : IDisposable
{
    private readonly Dictionary<string, PageRouteRegistration> _routes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ObservableObject> _keepAliveCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, ObservableObject> _fallbackFactory;
    private readonly Func<string, string, Task<bool>> _confirmLeaveAsync;

    private string _currentRoute = string.Empty;
    private ObservableObject? _currentViewModel;
    private PageCachePolicy _currentCachePolicy = PageCachePolicy.DisposeOnLeave;

    public string CurrentRoute => _currentRoute;
    public ObservableObject? CurrentViewModel => _currentViewModel;
    public event Action<NavigationChangedEventArgs>? Navigated;

    public NavigationService(
        Func<string, ObservableObject> fallbackFactory,
        Func<string, string, Task<bool>> confirmLeaveAsync)
    {
        _fallbackFactory = fallbackFactory;
        _confirmLeaveAsync = confirmLeaveAsync;
    }

    public void Register(PageRouteRegistration registration)
    {
        var normalized = MenuNormalizer.NormalizeRoutePath(registration.RoutePath);
        _routes[normalized] = registration with { RoutePath = normalized };
    }

    public bool IsRouteImplemented(string routePath)
        => _routes.ContainsKey(MenuNormalizer.NormalizeRoutePath(routePath));

    public T GetOrCreateKeepAlive<T>(string routePath) where T : ObservableObject
    {
        var normalized = MenuNormalizer.NormalizeRoutePath(routePath);
        if (_keepAliveCache.TryGetValue(normalized, out var cached) && cached is T existing)
        {
            return existing;
        }
        if (!_routes.TryGetValue(normalized, out var reg))
        {
            throw new InvalidOperationException($"路由未注册：{normalized}");
        }
        var instance = reg.Factory();
        if (reg.CachePolicy == PageCachePolicy.KeepAlive)
        {
            _keepAliveCache[normalized] = instance;
        }
        return (T)instance;
    }

    public async Task<bool> NavigateAsync(string routePath, IReadOnlyDictionary<string, object?>? parameters = null, bool bypassGuard = false)
    {
        var normalized = MenuNormalizer.NormalizeRoutePath(routePath);
        if (string.IsNullOrEmpty(normalized))
        {
            normalized = RoutePaths.Home;
        }

        if (!bypassGuard
            && !string.Equals(_currentRoute, normalized, StringComparison.OrdinalIgnoreCase)
            && _currentViewModel is INavigationGuard guard
            && guard.HasUnsavedChanges)
        {
            if (!await _confirmLeaveAsync("离开当前页面", guard.UnsavedChangesPrompt))
            {
                return false;
            }
        }

        var previousVm = _currentViewModel;
        var previousPolicy = _currentCachePolicy;
        var isSameRoute = string.Equals(_currentRoute, normalized, StringComparison.OrdinalIgnoreCase);

        ObservableObject targetVm;
        string groupTitle;
        string pageTitle;
        PageCachePolicy targetPolicy;

        if (_routes.TryGetValue(normalized, out var reg))
        {
            targetPolicy = reg.CachePolicy;
            groupTitle = reg.GroupTitle;
            pageTitle = reg.DefaultTitle;
            if (reg.CachePolicy == PageCachePolicy.KeepAlive)
            {
                if (!_keepAliveCache.TryGetValue(normalized, out targetVm!))
                {
                    targetVm = reg.Factory();
                    _keepAliveCache[normalized] = targetVm;
                }
            }
            else
            {
                targetVm = isSameRoute && previousVm is not null ? previousVm : reg.Factory();
            }
        }
        else
        {
            targetPolicy = PageCachePolicy.DisposeOnLeave;
            var desc = HomeWorkspaceHelper.FindModule(normalized);
            groupTitle = desc?.GroupTitle ?? "业务模块";
            pageTitle = desc?.Title ?? normalized;
            targetVm = _fallbackFactory(normalized);
        }

        if (!ReferenceEquals(previousVm, targetVm))
        {
            if (previousVm is INavigationLeaveAware leaveAware)
            {
                leaveAware.OnNavigatedFrom();
            }
            if (previousPolicy == PageCachePolicy.DisposeOnLeave && previousVm is IDisposable disposablePrev)
            {
                disposablePrev.Dispose();
            }
        }

        _currentRoute = normalized;
        _currentViewModel = targetVm;
        _currentCachePolicy = targetPolicy;

        Navigated?.Invoke(new NavigationChangedEventArgs(normalized, groupTitle, pageTitle, targetVm));

        if (targetVm is INavigationAware aware)
        {
            await aware.OnNavigatedToAsync(new NavigationRequest(normalized, parameters));
        }

        return true;
    }

    public bool HasAnyUnsavedKeepAliveWork()
    {
        if (_currentViewModel is INavigationGuard currentGuard && currentGuard.HasUnsavedChanges)
        {
            return true;
        }
        return _keepAliveCache.Values.OfType<INavigationGuard>().Any(g => g.HasUnsavedChanges);
    }

    public void Dispose()
    {
        if (_currentViewModel is INavigationLeaveAware leaveAware)
        {
            leaveAware.OnNavigatedFrom();
        }
        if (_currentViewModel is not null && _currentCachePolicy == PageCachePolicy.DisposeOnLeave)
        {
            (_currentViewModel as IDisposable)?.Dispose();
        }
        foreach (var vm in _keepAliveCache.Values)
        {
            (vm as IDisposable)?.Dispose();
        }
        _keepAliveCache.Clear();
    }
}
