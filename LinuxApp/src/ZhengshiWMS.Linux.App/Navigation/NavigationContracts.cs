using CommunityToolkit.Mvvm.ComponentModel;

namespace ZhengshiWMS.Linux.App.Navigation;

public enum PageCachePolicy
{
    KeepAlive,
    DisposeOnLeave
}

public sealed record NavigationRequest(
    string RoutePath,
    IReadOnlyDictionary<string, object?>? Parameters = null)
{
    public T? GetParameter<T>(string key)
        => Parameters is not null && Parameters.TryGetValue(key, out var val) && val is T typed ? typed : default;
}

public interface INavigationAware
{
    Task OnNavigatedToAsync(NavigationRequest request);
}

public interface INavigationLeaveAware
{
    void OnNavigatedFrom();
}

public interface INavigationGuard
{
    bool HasUnsavedChanges { get; }
    string UnsavedChangesPrompt { get; }
}

public interface IRefreshablePage
{
    Task RefreshPageAsync();
}

public sealed record PageRouteRegistration(
    string RoutePath,
    string DefaultTitle,
    string GroupTitle,
    PageCachePolicy CachePolicy,
    Func<ObservableObject> Factory);

public sealed record QuickSearchEntry(
    string RoutePath,
    string Title,
    string GroupTitle,
    string Description,
    string Badge,
    bool IsImplemented);
