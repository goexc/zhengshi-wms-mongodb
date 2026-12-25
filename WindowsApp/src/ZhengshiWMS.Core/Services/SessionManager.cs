using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Storage;

namespace ZhengshiWMS.Core.Services;

public sealed class UserSession
{
    private IReadOnlyList<MenuNode>? _normalizedMenus;

    public required LoginData Login { get; init; }
    public required UserProfile Profile { get; init; }
    public required AccountPermissions Permissions { get; init; }
    public required string ApiBaseUrl { get; init; }

    public IReadOnlyList<MenuNode> NormalizedMenus => _normalizedMenus ??= MenuNormalizer.PrepareNavigationMenus(Permissions.Menus);

    public string DisplayName => !string.IsNullOrWhiteSpace(Profile.Name) ? Profile.Name : Login.Name;
    public string CompanyName => !string.IsNullOrWhiteSpace(Profile.CompanyName) ? Profile.CompanyName : Login.CompanyName;
    public string DepartmentName => !string.IsNullOrWhiteSpace(Profile.DepartmentName) ? Profile.DepartmentName : Login.DepartmentName;
    public string Mobile => !string.IsNullOrWhiteSpace(Login.Mobile) ? Login.Mobile : Profile.Mobile;
}

public enum SessionRestoreStatus
{
    NoCache,
    Restored,
    Invalidated,
    NetworkError
}

public sealed record SessionRestoreResult(SessionRestoreStatus Status, UserSession? Session = null, string? ErrorMessage = null);

public sealed class SessionManager
{
    private readonly IWmsApiClient _apiClient;
    private readonly IAppConfigStore _configStore;
    private readonly ISessionStore _sessionStore;
    private readonly IRedactedLogger? _logger;
    private int _unauthorizedGuard;

    public AppConfig Config { get; private set; }
    public UserSession? CurrentSession { get; private set; }

    public event Action? SessionExpired;

    public SessionManager(
        IWmsApiClient apiClient,
        IAppConfigStore configStore,
        ISessionStore sessionStore,
        IRedactedLogger? logger = null)
    {
        _apiClient = apiClient;
        _configStore = configStore;
        _sessionStore = sessionStore;
        _logger = logger;

        Config = _configStore.Load();
        _apiClient.ConfigureBaseUrl(Config.ApiBaseUrl);
        _apiClient.UnauthorizedDetected += OnApiUnauthorized;
    }

    public async Task<SessionRestoreResult> TryRestoreAsync(CancellationToken ct = default)
    {
        CachedSession? cached;
        try
        {
            cached = _sessionStore.Load();
        }
        catch (Exception ex)
        {
            _logger?.Warn($"本地加密会话无法解密，已自动清理：{ex.GetType().Name}");
            SafeDeleteSession();
            return new SessionRestoreResult(SessionRestoreStatus.Invalidated, ErrorMessage: "缓存登录状态损坏或已失效，请重新登录");
        }

        if (cached is null)
        {
            return new SessionRestoreResult(SessionRestoreStatus.NoCache);
        }

        if (!string.Equals(cached.ApiBaseUrl.Trim().TrimEnd('/'), Config.ApiBaseUrl.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
        {
            SafeDeleteSession();
            return new SessionRestoreResult(SessionRestoreStatus.Invalidated, ErrorMessage: "服务端环境已变更，请重新登录");
        }

        if (cached.ExpiresAt <= DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds())
        {
            SafeDeleteSession();
            return new SessionRestoreResult(SessionRestoreStatus.Invalidated, ErrorMessage: "登录状态已过期，请重新登录");
        }

        _apiClient.ConfigureBaseUrl(Config.ApiBaseUrl);
        _apiClient.SetToken(cached.Token);

        try
        {
            var profile = await _apiClient.GetProfileAsync(ct).ConfigureAwait(false);
            var perms = await _apiClient.GetPermissionsAsync(ct).ConfigureAwait(false);
            var session = new UserSession
            {
                ApiBaseUrl = Config.ApiBaseUrl,
                Profile = profile,
                Permissions = perms,
                Login = new LoginData
                {
                    Name = profile.Name,
                    Mobile = cached.Mobile,
                    DepartmentName = profile.DepartmentName,
                    CompanyName = profile.CompanyName,
                    Token = cached.Token,
                    Exp = cached.ExpiresAt
                }
            };
            CurrentSession = session;
            Interlocked.Exchange(ref _unauthorizedGuard, 0);
            return new SessionRestoreResult(SessionRestoreStatus.Restored, session);
        }
        catch (ApiBusinessException ex) when (ex.Code is 400 or 401 or 403)
        {
            _apiClient.SetToken(null);
            SafeDeleteSession();
            return new SessionRestoreResult(SessionRestoreStatus.Invalidated, ErrorMessage: $"登录状态已失效：{ex.BusinessMessage}");
        }
        catch (Exception ex)
        {
            _apiClient.SetToken(null);
            return new SessionRestoreResult(SessionRestoreStatus.NetworkError, ErrorMessage: $"无法在线验证登录状态：{ApiErrorFormatter.Format(ex)}");
        }
    }

    public async Task<UserSession> LoginAsync(string mobile, string password, bool rememberUser, bool keepLoggedIn, CancellationToken ct = default)
    {
        var cleanMobile = mobile.Trim();
        _apiClient.ConfigureBaseUrl(Config.ApiBaseUrl);
        _apiClient.SetToken(null);

        var loginData = await _apiClient.LoginAsync(cleanMobile, password, ct).ConfigureAwait(false);
        _apiClient.SetToken(loginData.Token);

        try
        {
            var profile = await _apiClient.GetProfileAsync(ct).ConfigureAwait(false);
            var perms = await _apiClient.GetPermissionsAsync(ct).ConfigureAwait(false);

            Config.RememberUser = rememberUser;
            Config.KeepLoggedIn = keepLoggedIn;
            Config.Mobile = rememberUser ? cleanMobile : string.Empty;
            _configStore.Save(Config);

            if (keepLoggedIn)
            {
                _sessionStore.Save(new CachedSession
                {
                    Token = loginData.Token,
                    ExpiresAt = loginData.Exp,
                    Mobile = cleanMobile,
                    ApiBaseUrl = Config.ApiBaseUrl
                });
            }
            else
            {
                SafeDeleteSession();
            }

            var session = new UserSession
            {
                ApiBaseUrl = Config.ApiBaseUrl,
                Login = loginData,
                Profile = profile,
                Permissions = perms
            };
            CurrentSession = session;
            Interlocked.Exchange(ref _unauthorizedGuard, 0);
            return session;
        }
        catch
        {
            _apiClient.SetToken(null);
            throw;
        }
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try
        {
            await _apiClient.LogoutAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.Warn($"退出登录请求未确认成功（仍将强制清除本地会话）：{ex.GetType().Name}");
        }
        finally
        {
            ClearLocalSession();
        }
    }

    public void ClearLocalSession()
    {
        CurrentSession = null;
        _apiClient.SetToken(null);
        SafeDeleteSession();
    }

    public void SaveConfig() => _configStore.Save(Config);

    private void OnApiUnauthorized()
    {
        if (CurrentSession is null)
        {
            return;
        }
        if (Interlocked.Exchange(ref _unauthorizedGuard, 1) != 0)
        {
            return;
        }
        ClearLocalSession();
        SessionExpired?.Invoke();
    }

    private void SafeDeleteSession()
    {
        try
        {
            _sessionStore.Delete();
        }
        catch
        {
            // ignore cleanup errors
        }
    }
}
