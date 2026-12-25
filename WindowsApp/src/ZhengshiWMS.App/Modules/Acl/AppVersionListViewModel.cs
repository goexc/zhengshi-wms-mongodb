using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public sealed class AppVersionRowVm
{
    public AppVersionRowVm(AppVersionItem item, string apiBaseUrl, bool canChangeStatus = true, bool canDelete = true)
    {
        Item = item;
        IsAndroid = string.Equals(item.Platform, AppVersionPlatforms.Android, StringComparison.OrdinalIgnoreCase);
        IsWindows = string.Equals(item.Platform, AppVersionPlatforms.Windows, StringComparison.OrdinalIgnoreCase);
        PlatformLabel = AppVersionPlatforms.Label(item.Platform);
        IsPublished = string.Equals(item.Status, AppVersionStatuses.Published, StringComparison.Ordinal);
        IsDraft = string.Equals(item.Status, AppVersionStatuses.Draft, StringComparison.Ordinal);
        StatusLabel = string.IsNullOrWhiteSpace(item.StatusLabel) ? AppVersionStatuses.Label(item.Status) : item.StatusLabel;
        VersionSummary = $"v{item.VersionName}  (code {item.VersionCode})";
        PolicySummary = item.ForceUpdate
            ? (item.MinSupportedVersionCode > 0 ? $"强制更新 · 最低≥{item.MinSupportedVersionCode}" : "强制更新")
            : (item.MinSupportedVersionCode > 0 ? $"可选更新 · 最低≥{item.MinSupportedVersionCode}" : "可选更新");
        FileSummary = item.FilePruned
            ? "安装包已按策略自动清理"
            : string.IsNullOrWhiteSpace(item.OriginalFileName)
                ? (string.IsNullOrWhiteSpace(item.FileName) ? "未上传" : $"{item.FileName} ({AclDomainHelper.FormatFileSize(item.FileSize)})")
                : $"{item.OriginalFileName} ({AclDomainHelper.FormatFileSize(item.FileSize)})";
        ResolvedDownloadUrl = AclDomainHelper.ResolveDownloadUrl(apiBaseUrl, item.DownloadUrl);
        CanDownload = IsPublished && !item.FilePruned && !string.IsNullOrWhiteSpace(ResolvedDownloadUrl);
        CanShowQr = IsAndroid && CanDownload;
        ShowPublish = canChangeStatus && !IsPublished;
        CanPublish = ShowPublish && !item.FilePruned;
        CanUnpublish = canChangeStatus && IsPublished;
        CanDeleteRow = canDelete && !IsPublished;
        PublishedAtText = BeijingTime.FormatDateTime(item.PublishedAt);
        CreatedAtText = BeijingTime.FormatDateTime(item.CreatedAt);
    }

    public AppVersionItem Item { get; }
    public string Id => Item.Id;
    public bool IsAndroid { get; }
    public bool IsWindows { get; }
    public string PlatformLabel { get; }
    public string VersionSummary { get; }
    public string PolicySummary { get; }
    public string Title => Item.Title;
    public string FileSummary { get; }
    public bool FilePruned => Item.FilePruned;
    public bool IsPublished { get; }
    public bool IsDraft { get; }
    public string StatusLabel { get; }
    public long DownloadCount => Item.DownloadCount;
    public string PublishedAtText { get; }
    public string CreatedAtText { get; }
    public string ResolvedDownloadUrl { get; }
    public bool CanDownload { get; }
    public bool CanShowQr { get; }
    public bool ShowPublish { get; }
    public bool CanPublish { get; }
    public bool CanUnpublish { get; }
    public bool CanDeleteRow { get; }
}

public sealed partial class AppVersionListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _notify;
    private bool _initialized;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _selectedPlatform = string.Empty;
    [ObservableProperty] private string _selectedStatus = string.Empty;
    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private string _retentionBannerText = "安装包保留策略：加载中...";

    public ObservableCollection<AppVersionRowVm> Items { get; } = [];

    public IReadOnlyList<AclFilterOption> PlatformOptions { get; } =
    [
        new(string.Empty, "全部平台"),
        new(AppVersionPlatforms.Android, "Android 移动端"),
        new(AppVersionPlatforms.Windows, "Windows 桌面端")
    ];

    public IReadOnlyList<AclFilterOption> StatusOptions { get; } =
    [
        new(string.Empty, "全部状态"),
        new(AppVersionStatuses.Draft, "草稿"),
        new(AppVersionStatuses.Published, "已发布"),
        new(AppVersionStatuses.Disabled, "已下架")
    ];

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanChangeStatus { get; }
    public bool CanDelete { get; }

    public AppVersionListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _notify = notify;

        var buttons = session.Permissions.Buttons;
        CanAdd = PermissionChecker.CanAddAppVersion(buttons);
        CanEdit = PermissionChecker.CanEditAppVersion(buttons);
        CanChangeStatus = PermissionChecker.CanChangeAppVersionStatus(buttons);
        CanDelete = PermissionChecker.CanDeleteAppVersion(buttons);
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_initialized)
        {
            _initialized = true;
            await LoadPageAsync(1);
        }
    }

    public Task RefreshPageAsync() => LoadPageAsync(CurrentPage);

    [RelayCommand]
    public Task QueryAsync() => LoadPageAsync(1);

    [RelayCommand]
    private async Task ResetAsync()
    {
        SelectedPlatform = string.Empty;
        SelectedStatus = string.Empty;
        Keyword = string.Empty;
        await LoadPageAsync(1);
    }

    public async Task LoadPageAsync(int page)
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var safePage = Math.Max(1, page);
            var data = await _apiClient.GetAppVersionsAsync(new AppVersionPageQuery
            {
                Page = safePage,
                Size = Math.Clamp(PageSize, 5, 100),
                Platform = string.IsNullOrWhiteSpace(SelectedPlatform) ? null : SelectedPlatform,
                Status = string.IsNullOrWhiteSpace(SelectedStatus) ? null : SelectedStatus,
                Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim()
            });

            CurrentPage = safePage;
            TotalCount = data.Total;
            var keep = data.KeepLatestFiles > 0 ? data.KeepLatestFiles : 3;
            RetentionBannerText = $"服务端保留策略：按平台与应用分别保留最新 {keep} 个安装包磁盘文件（优先永久保护当前最新已发布版本），更早历史包将自动清理释放磁盘。";
            Items.Clear();
            foreach (var item in data.List)
            {
                Items.Add(new AppVersionRowVm(item, _apiClient.BaseUrl, CanChangeStatus, CanDelete));
            }
            _notify($"客户端版本已加载：共 {TotalCount} 条", false);
        }
        catch (Exception ex)
        {
            _notify($"加载客户端版本失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (!CanAdd) return;
        if (_dialogs.ShowAppVersionEditorDialog(editingVersion: null))
        {
            await LoadPageAsync(1);
        }
    }

    [RelayCommand]
    private async Task EditAsync(AppVersionRowVm? row)
    {
        if (!CanEdit || row is null) return;
        if (_dialogs.ShowAppVersionEditorDialog(editingVersion: row.Item))
        {
            await LoadPageAsync(CurrentPage);
        }
    }

    [RelayCommand]
    private async Task PublishAsync(AppVersionRowVm? row)
    {
        if (!CanChangeStatus || row is null || !row.CanPublish) return;
        if (!_dialogs.Confirm(
            "发布版本上线",
            $"确定将「{row.PlatformLabel} {row.VersionSummary}」发布上线吗？\r\n服务端将实时复验磁盘安装包完整度、SHA-256 哈希及清单元数据后生效。",
            warning: false))
        {
            return;
        }
        try
        {
            await _apiClient.UpdateAppVersionStatusAsync(row.Id, AppVersionStatuses.Published);
            _notify($"版本 {row.VersionSummary} 已发布上线", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("发布失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task UnpublishAsync(AppVersionRowVm? row)
    {
        if (!CanChangeStatus || row is null || !row.CanUnpublish) return;
        if (!_dialogs.Confirm(
            "紧急下架版本",
            $"确定将「{row.PlatformLabel} {row.VersionSummary}」下架吗？\r\n下架后客户端将不再检测到此版本更新。",
            warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.UpdateAppVersionStatusAsync(row.Id, AppVersionStatuses.Disabled);
            _notify($"版本 {row.VersionSummary} 已下架", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("下架失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private void ShowQrCode(AppVersionRowVm? row)
    {
        if (row is null || !row.CanShowQr) return;
        _dialogs.ShowAppVersionQrDialog(row.Item, row.ResolvedDownloadUrl);
    }

    [RelayCommand]
    private void OpenDownload(AppVersionRowVm? row)
    {
        if (row is null || !row.CanDownload) return;
        if (!DialogWindowHelper.IsSafeHttpUrl(row.ResolvedDownloadUrl, out var uri))
        {
            _dialogs.ShowWarning("不安全的下载链接", "仅允许通过 HTTP/HTTPS 协议打开安装包下载地址。");
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(uri!.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("打开下载链接失败", ex.Message);
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(AppVersionRowVm? row)
    {
        if (!CanDelete || row is null || !row.CanDeleteRow) return;
        if (!_dialogs.Confirm(
            "删除版本记录",
            $"确定删除「{row.PlatformLabel} {row.VersionSummary}」吗？\r\n删除将同步清理服务端磁盘安装包（已发布版本需先下架才可删除）。",
            warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.RemoveAppVersionAsync(row.Id);
            _notify($"已删除版本 {row.VersionSummary}", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }
}
