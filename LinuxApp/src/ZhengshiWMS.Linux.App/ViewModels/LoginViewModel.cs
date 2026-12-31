using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.Infrastructure.Configuration;

namespace ZhengshiWMS.Linux.App.ViewModels;

public sealed partial class LoginViewModel : ObservableObject
{
    private readonly SessionManager _sessionManager;

    [ObservableProperty] private string _mobile;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private bool _rememberUser;
    [ObservableProperty] private bool _keepLoggedIn;
    [ObservableProperty] private bool _showPassword;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = "请输入手机号和密码登录正时 WMS。";
    [ObservableProperty] private bool _hasError;

    public string ApiBaseUrl { get; }
    public bool IsProductionEnv { get; }
    public string EnvironmentBadge { get; }
    public string EnvironmentDetail { get; }
    public string VersionText => $"v{LinuxClientConstants.AppVersion}";

    public event Action<UserSession>? LoginSucceeded;
    public event Action? FocusPasswordRequested;

    public LoginViewModel(SessionManager sessionManager, string? initialNotice = null)
    {
        _sessionManager = sessionManager;
        var cfg = _sessionManager.Config;
        _mobile = cfg.RememberUser ? cfg.Mobile : string.Empty;
        _rememberUser = cfg.RememberUser;
        _keepLoggedIn = cfg.KeepLoggedIn;

        ApiBaseUrl = cfg.ApiBaseUrl;
        IsProductionEnv = string.Equals(
            cfg.ApiBaseUrl.Trim().TrimEnd('/'),
            ClientConstants.DefaultApiBaseUrl,
            StringComparison.OrdinalIgnoreCase);
        EnvironmentBadge = IsProductionEnv ? "线上生产环境" : "自定义测试环境";
        EnvironmentDetail = IsProductionEnv
            ? $"直连正式业务库 · {cfg.ApiBaseUrl}"
            : $"环境变量覆盖 · {cfg.ApiBaseUrl}";

        if (!string.IsNullOrWhiteSpace(initialNotice))
        {
            _statusMessage = initialNotice;
            _hasError = true;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task LoginAsync()
    {
        var mobile = Mobile?.Trim() ?? string.Empty;
        var password = Password ?? string.Empty;
        if (string.IsNullOrWhiteSpace(mobile) || string.IsNullOrWhiteSpace(password))
        {
            HasError = true;
            StatusMessage = "请完整填写手机号和登录密码。";
            return;
        }

        IsBusy = true;
        HasError = false;
        StatusMessage = "正在验证账号身份与功能权限……";
        LoginCommand.NotifyCanExecuteChanged();

        try
        {
            var session = await _sessionManager.LoginAsync(mobile, password, RememberUser, KeepLoggedIn);
            Password = string.Empty;
            StatusMessage = "登录成功，正在打开工作台……";
            LoginSucceeded?.Invoke(session);
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"登录失败：{ApiErrorFormatter.Format(ex)}";
            Password = string.Empty;
            FocusPasswordRequested?.Invoke();
        }
        finally
        {
            IsBusy = false;
            LoginCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanSubmit() => !IsBusy;
}
