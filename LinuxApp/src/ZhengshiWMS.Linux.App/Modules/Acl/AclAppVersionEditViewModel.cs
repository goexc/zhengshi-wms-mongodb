using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Linux.App.Modules.Finance;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public sealed partial class AclAppVersionEditViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly AppVersionItem? _editing;

    public bool IsEdit => _editing is not null && !string.IsNullOrWhiteSpace(_editing.Id);
    public IReadOnlyList<FilterChoice> PlatformOptions { get; } = AppVersionPlatforms.All.Select(p => new FilterChoice(p, AppVersionPlatforms.Label(p))).ToList();

    [ObservableProperty] private FilterChoice _selectedPlatform;
    [ObservableProperty] private string _versionName = string.Empty;
    [ObservableProperty] private string _versionCodeText = string.Empty;
    [ObservableProperty] private string _minSupportedCodeText = "0";
    [ObservableProperty] private bool _forceUpdate;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _releaseNotes = string.Empty;
    [ObservableProperty] private string _fileName = string.Empty;
    [ObservableProperty] private string _originalFileName = string.Empty;
    [ObservableProperty] private string _uploadStatus = "尚未上传安装包（支持 .apk / .exe）";
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => IsEdit ? $"编辑客户端版本 · v{_editing!.VersionName}" : "发布新客户端版本";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public event Action<bool>? RequestClose;

    public AclAppVersionEditViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, AppVersionItem? editing = null)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _editing = editing;
        _selectedPlatform = PlatformOptions[0];

        if (editing is not null)
        {
            _selectedPlatform = PlatformOptions.FirstOrDefault(p => p.Value == editing.Platform) ?? PlatformOptions[0];
            _versionName = editing.VersionName;
            _versionCodeText = editing.VersionCode.ToString();
            _minSupportedCodeText = editing.MinSupportedVersionCode.ToString();
            _forceUpdate = editing.ForceUpdate;
            _title = editing.Title;
            _releaseNotes = editing.ReleaseNotes;
            _fileName = editing.FileName;
            _originalFileName = editing.OriginalFileName;
            if (!string.IsNullOrWhiteSpace(editing.FileName))
                _uploadStatus = $"已绑定安装包：{editing.OriginalFileName} ({editing.FileSize / 1024.0 / 1024.0:0.00} MB)";
        }
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task UploadPackageAsync()
    {
        if (IsUploading) return;
        var isWin = string.Equals(SelectedPlatform.Value, AppVersionPlatforms.Windows, StringComparison.OrdinalIgnoreCase);
        var path = await _dialogs.PickFileAsync(
            isWin ? "选择 Windows 安装包 (.exe)" : "选择 Android 安装包 (.apk)",
            isWin ? ["*.exe"] : ["*.apk"],
            isWin ? "Windows 安装程序" : "Android 安装包");
        if (string.IsNullOrWhiteSpace(path)) return;

        IsUploading = true;
        UploadStatus = "正在上传安装包并校验 SHA-256……";
        ErrorMessage = string.Empty;
        try
        {
            var data = await _apiClient.UploadAppVersionPackageAsync(path, SelectedPlatform.Value);
            FileName = data.FileName;
            OriginalFileName = data.OriginalFileName;
            if (!string.IsNullOrWhiteSpace(data.ParsedVersionName)) VersionName = data.ParsedVersionName;
            if (data.ParsedVersionCode > 0) VersionCodeText = data.ParsedVersionCode.ToString();
            UploadStatus = $"上传成功：{data.OriginalFileName} ({data.FileSize / 1024.0 / 1024.0:0.00} MB)";
        }
        catch (Exception ex)
        {
            UploadStatus = "上传失败";
            ErrorMessage = $"安装包上传失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally { IsUploading = false; }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving || IsUploading) return;
        ErrorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(VersionName)) { ErrorMessage = "版本号（如 2.3.0）不能为空。"; return; }
        if (!long.TryParse(VersionCodeText?.Trim(), out var vCode) || vCode <= 0) { ErrorMessage = "整型 versionCode 必须为正整数。"; return; }
        _ = long.TryParse(MinSupportedCodeText?.Trim(), out var minCode);

        IsSaving = true;
        try
        {
            var req = new AppVersionSaveRequest
            {
                Id = _editing?.Id,
                Platform = SelectedPlatform.Value,
                VersionName = VersionName.Trim(),
                VersionCode = vCode,
                MinSupportedVersionCode = Math.Max(0, minCode),
                ForceUpdate = ForceUpdate,
                Title = string.IsNullOrWhiteSpace(Title) ? $"正时 WMS v{VersionName.Trim()}" : Title.Trim(),
                ReleaseNotes = ReleaseNotes?.Trim() ?? string.Empty,
                FileName = string.IsNullOrWhiteSpace(FileName) ? null : FileName,
                OriginalFileName = string.IsNullOrWhiteSpace(OriginalFileName) ? null : OriginalFileName
            };
            if (IsEdit) await _apiClient.UpdateAppVersionAsync(req);
            else await _apiClient.AddAppVersionAsync(req);
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) { ErrorMessage = $"保存版本失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() { if (!IsSaving) RequestClose?.Invoke(false); }
}
