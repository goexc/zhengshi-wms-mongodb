using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public sealed partial class AppVersionEditorViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly AppVersionItem? _editing;
    private CancellationTokenSource? _uploadCts;

    [ObservableProperty] private string _platform = AppVersionPlatforms.Android;
    [ObservableProperty] private string _versionName = string.Empty;
    [ObservableProperty] private string _versionCodeText = string.Empty;
    [ObservableProperty] private string _minSupportedVersionCodeText = "0";
    [ObservableProperty] private bool _forceUpdate;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _releaseNotes = string.Empty;
    [ObservableProperty] private string _fileName = string.Empty;
    [ObservableProperty] private string _originalFileName = string.Empty;
    [ObservableProperty] private long _fileSize;
    [ObservableProperty] private string _sha256 = string.Empty;
    [ObservableProperty] private string _parsedPackageSummary = string.Empty;

    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private double _uploadProgressPercent;
    [ObservableProperty] private string _uploadStatusText = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public IReadOnlyList<AclFilterOption> PlatformOptions { get; } =
    [
        new(AppVersionPlatforms.Android, "Android 移动端 (.apk)"),
        new(AppVersionPlatforms.Windows, "Windows 桌面端 (.exe / .msi / .zip)")
    ];

    public bool IsCreate => _editing is null;
    public bool IsPublishedEdit => _editing is not null && string.Equals(_editing.Status, AppVersionStatuses.Published, StringComparison.Ordinal);
    public bool CanUploadPackage => !IsPublishedEdit && !IsUploading && !IsSaving;
    public bool CanChangePlatform => IsCreate && !IsUploading && !IsSaving;
    public bool CanSaveOrCancel => !IsUploading && !IsSaving;
    public bool HasUploadedFile => !string.IsNullOrWhiteSpace(FileName);
    public string WindowTitle => IsCreate ? "新增客户端版本" : $"编辑版本 · v{_editing!.VersionName} (code {_editing.VersionCode})";
    public string FileSizeText => AclDomainHelper.FormatFileSize(FileSize);

    public event Action<bool>? CloseRequested;

    public AppVersionEditorViewModel(IWmsApiClient apiClient, IDialogService dialogs, AppVersionItem? editingVersion)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _editing = editingVersion;

        if (_editing is not null)
        {
            _platform = _editing.Platform;
            _versionName = _editing.VersionName;
            _versionCodeText = _editing.VersionCode.ToString();
            _minSupportedVersionCodeText = _editing.MinSupportedVersionCode.ToString();
            _forceUpdate = _editing.ForceUpdate;
            _title = _editing.Title;
            _releaseNotes = _editing.ReleaseNotes;
            _fileName = _editing.FilePruned ? string.Empty : _editing.FileName;
            _originalFileName = _editing.FilePruned ? string.Empty : _editing.OriginalFileName;
            _fileSize = _editing.FilePruned ? 0 : _editing.FileSize;
            _sha256 = _editing.FilePruned ? string.Empty : _editing.Sha256;
        }
    }

    partial void OnPlatformChanged(string value)
    {
        if (IsCreate)
        {
            // 切换平台时重置已上传文件元数据与进度，避免错绑跨平台安装包
            FileName = string.Empty;
            OriginalFileName = string.Empty;
            FileSize = 0;
            Sha256 = string.Empty;
            ParsedPackageSummary = string.Empty;
            UploadProgressPercent = 0;
            UploadStatusText = string.Empty;
        }
    }

    partial void OnFileNameChanged(string value) => OnPropertyChanged(nameof(HasUploadedFile));
    partial void OnFileSizeChanged(long value) => OnPropertyChanged(nameof(FileSizeText));
    partial void OnIsUploadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanUploadPackage));
        OnPropertyChanged(nameof(CanChangePlatform));
        OnPropertyChanged(nameof(CanSaveOrCancel));
    }

    partial void OnIsSavingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanUploadPackage));
        OnPropertyChanged(nameof(CanChangePlatform));
        OnPropertyChanged(nameof(CanSaveOrCancel));
    }

    [RelayCommand]
    private void CancelUpload()
    {
        _uploadCts?.Cancel();
    }

    [RelayCommand]
    private async Task PickAndUploadPackageAsync()
    {
        if (!CanUploadPackage) return;
        ErrorMessage = string.Empty;

        var uploadPlatform = Platform;
        var isWindows = string.Equals(uploadPlatform, AppVersionPlatforms.Windows, StringComparison.OrdinalIgnoreCase);
        var filter = isWindows
            ? "Windows 安装包 (*.exe;*.msi;*.zip)|*.exe;*.msi;*.zip|所有文件 (*.*)|*.*"
            : "Android 安装包 (*.apk)|*.apk|所有文件 (*.*)|*.*";
        var filePath = _dialogs.PickPackageFile(isWindows ? "选择 Windows 安装包" : "选择 Android APK 安装包", filter);
        if (string.IsNullOrWhiteSpace(filePath)) return;

        _uploadCts?.Cancel();
        _uploadCts?.Dispose();
        _uploadCts = new CancellationTokenSource();
        var ct = _uploadCts.Token;

        IsUploading = true;
        UploadProgressPercent = 0;
        UploadStatusText = "正在流式上传安装包，大文件请耐心等待...";
        try
        {
            var progress = new Progress<double>(ratio =>
            {
                var pct = Math.Round(Math.Clamp(ratio * 100d, 0d, 100d), 1);
                UploadProgressPercent = pct;
                UploadStatusText = pct >= 100d
                    ? "文件传输完成，服务端正在校验魔数、SHA-256 与清单..."
                    : $"正在流式上传安装包... {pct:0.0}%";
            });

            var result = await _apiClient.UploadAppVersionPackageAsync(filePath, uploadPlatform, progress, ct);
            if (!string.Equals(Platform, uploadPlatform, StringComparison.Ordinal))
            {
                return;
            }

            // Android 编辑态防止覆盖成 versionCode 不一致的 APK
            if (!IsCreate
                && string.Equals(uploadPlatform, AppVersionPlatforms.Android, StringComparison.OrdinalIgnoreCase)
                && result.ParsedVersionCode > 0
                && result.ParsedVersionCode != _editing!.VersionCode)
            {
                ErrorMessage = $"上传的 APK 版本号（versionCode={result.ParsedVersionCode}）与当前编辑版本（{_editing.VersionCode}）不一致，已拦截替换并保留原包。";
                UploadStatusText = string.Empty;
                return;
            }

            FileName = result.FileName;
            OriginalFileName = result.OriginalFileName;
            FileSize = result.FileSize;
            Sha256 = result.Sha256;

            if (result.ParsedVersionCode > 0)
            {
                ParsedPackageSummary = $"APK 解析成功：{result.ParsedPackageName} ｜ v{result.ParsedVersionName} (code {result.ParsedVersionCode})";
                if (IsCreate)
                {
                    VersionCodeText = result.ParsedVersionCode.ToString();
                    if (!string.IsNullOrWhiteSpace(result.ParsedVersionName))
                    {
                        VersionName = result.ParsedVersionName;
                        if (string.IsNullOrWhiteSpace(Title))
                        {
                            Title = $"发现新版本 v{result.ParsedVersionName}";
                        }
                    }
                }
                else if (!string.IsNullOrWhiteSpace(result.ParsedVersionName))
                {
                    VersionName = result.ParsedVersionName;
                }
            }
            else
            {
                ParsedPackageSummary = string.Empty;
            }

            UploadStatusText = $"上传校验成功：{result.OriginalFileName}（{AclDomainHelper.FormatFileSize(result.FileSize)}）";
        }
        catch (OperationCanceledException)
        {
            UploadStatusText = "已取消本次安装包上传。";
            UploadProgressPercent = 0;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"上传失败：{ApiErrorFormatter.Format(ex)}";
            UploadStatusText = string.Empty;
        }
        finally
        {
            IsUploading = false;
            _uploadCts?.Dispose();
            _uploadCts = null;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving || IsUploading) return;
        ErrorMessage = string.Empty;

        if (!long.TryParse(VersionCodeText.Trim(), out var versionCode) || versionCode < 1)
        {
            ErrorMessage = "整型版本号（versionCode）必须为大于等于 1 的整数";
            return;
        }
        long minSupported = 0;
        var minRaw = MinSupportedVersionCodeText.Trim();
        if (!string.IsNullOrEmpty(minRaw) && (!long.TryParse(minRaw, out minSupported) || minSupported < 0))
        {
            ErrorMessage = "最低兼容版本号必须为大于等于 0 的整数";
            return;
        }

        var req = new AppVersionSaveRequest
        {
            Id = _editing?.Id,
            Platform = Platform,
            VersionName = VersionName.Trim(),
            VersionCode = versionCode,
            MinSupportedVersionCode = minSupported,
            ForceUpdate = ForceUpdate,
            Title = Title.Trim(),
            ReleaseNotes = ReleaseNotes.Trim(),
            FileName = IsPublishedEdit ? null : (string.IsNullOrWhiteSpace(FileName) ? null : FileName.Trim()),
            OriginalFileName = IsPublishedEdit ? null : (string.IsNullOrWhiteSpace(OriginalFileName) ? null : OriginalFileName.Trim())
        };

        var err = AclDomainHelper.ValidateAppVersionSave(req, IsCreate, IsPublishedEdit);
        if (err is not null)
        {
            ErrorMessage = err;
            return;
        }

        IsSaving = true;
        try
        {
            if (IsCreate)
            {
                await _apiClient.AddAppVersionAsync(req);
            }
            else
            {
                await _apiClient.UpdateAppVersionAsync(req);
            }
            CloseRequested?.Invoke(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!CanSaveOrCancel) return;
        CloseRequested?.Invoke(false);
    }
}
