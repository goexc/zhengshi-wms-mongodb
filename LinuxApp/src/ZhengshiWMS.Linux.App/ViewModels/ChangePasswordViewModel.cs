using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.Linux.App.ViewModels;

public sealed partial class ChangePasswordViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;

    [ObservableProperty] private string _oldPassword = string.Empty;
    [ObservableProperty] private string _newPassword = string.Empty;
    [ObservableProperty] private string _confirmPassword = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = "修改成功后将自动安全退出，请使用新密码重新登录。";
    [ObservableProperty] private bool _hasError;

    public event Action<bool>? RequestClose;

    public ChangePasswordViewModel(IWmsApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(OldPassword) || string.IsNullOrWhiteSpace(NewPassword))
        {
            HasError = true;
            StatusMessage = "请填写原密码和新密码。";
            return;
        }
        if (NewPassword.Length < 6)
        {
            HasError = true;
            StatusMessage = "新密码长度不能少于 6 位。";
            return;
        }
        if (!string.Equals(NewPassword, ConfirmPassword, StringComparison.Ordinal))
        {
            HasError = true;
            StatusMessage = "两次输入的新密码不一致。";
            return;
        }

        IsBusy = true;
        HasError = false;
        StatusMessage = "正在提交修改密码……";
        try
        {
            await _apiClient.ChangePasswordAsync(OldPassword, NewPassword);
            RequestClose?.Invoke(true);
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"修改失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsBusy) RequestClose?.Invoke(false);
    }
}
