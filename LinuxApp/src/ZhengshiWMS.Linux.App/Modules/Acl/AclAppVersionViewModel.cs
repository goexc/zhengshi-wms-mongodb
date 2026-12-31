using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Finance;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public sealed class AppVersionRowVm
{
    public AppVersionItem Raw { get; }
    public AppVersionRowVm(AppVersionItem raw) => Raw = raw;
    public string PlatformLabel => AppVersionPlatforms.Label(Raw.Platform);
    public string VersionDisplay => $"v{Raw.VersionName} (Code {Raw.VersionCode})";
    public string FileSizeText => Raw.FileSize > 0 ? $"{Raw.FileSize / 1024.0 / 1024.0:0.00} MB" : (Raw.FilePruned ? "已清理" : "—");
    public string StatusLabel => string.IsNullOrWhiteSpace(Raw.StatusLabel) ? AppVersionStatuses.Label(Raw.Status) : Raw.StatusLabel;
    public string ForceLabel => Raw.ForceUpdate ? "强制" : "可选";
    public string PublishedText => Raw.PublishedAt > 0 ? BeijingTime.FormatDateTime(Raw.PublishedAt) : "未发布";
    public bool IsPublished => string.Equals(Raw.Status, AppVersionStatuses.Published, StringComparison.OrdinalIgnoreCase);
    public string PublishToggleLabel => IsPublished ? "下架" : "发布上线";
}

public sealed partial class AclAppVersionViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private CancellationTokenSource? _loadCts;

    public ObservableCollection<AppVersionRowVm> Versions { get; } = [];
    public IReadOnlyList<FilterChoice> PlatformOptions { get; } =
    [
        new("", "全部平台"),
        new(AppVersionPlatforms.Android, "Android 移动端"),
        new(AppVersionPlatforms.Windows, "Windows 桌面端")
    ];
    public IReadOnlyList<FilterChoice> StatusOptions { get; } =
    [
        new("", "全部状态"),
        new(AppVersionStatuses.Draft, "草稿"),
        new(AppVersionStatuses.Published, "已发布"),
        new(AppVersionStatuses.Disabled, "已下架")
    ];

    [ObservableProperty] private FilterChoice _selectedPlatform;
    [ObservableProperty] private FilterChoice _selectedStatus;
    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanChangeStatus { get; }
    public bool CanDelete { get; }

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 个版本记录 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;

    public AclAppVersionViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;
        _selectedPlatform = PlatformOptions[0];
        _selectedStatus = StatusOptions[0];

        var btns = session.Permissions.Buttons;
        CanAdd = PermissionChecker.CanAddAppVersion(btns);
        CanEdit = PermissionChecker.CanEditAppVersion(btns);
        CanChangeStatus = PermissionChecker.CanChangeAppVersionStatus(btns);
        CanDelete = PermissionChecker.CanDeleteAppVersion(btns);
    }

    public async Task OnNavigatedToAsync(NavigationRequest request) { if (Versions.Count == 0) await LoadAsync(); }
    public Task RefreshPageAsync() => LoadAsync();

    [RelayCommand] private async Task QueryAsync() { CurrentPage = 1; await LoadAsync(); }
    [RelayCommand] private async Task AddNewAsync() { if (CanAdd && await _dialogs.ShowAppVersionEditDialogAsync(null)) { _onNotify("客户端版本草稿已创建", false); await LoadAsync(); } }
    [RelayCommand] private async Task EditRowAsync(AppVersionRowVm? row) { if (row is not null && CanEdit && await _dialogs.ShowAppVersionEditDialogAsync(row.Raw)) { _onNotify($"版本 v{row.Raw.VersionName} 已更新", false); await LoadAsync(); } }

    [RelayCommand]
    private async Task TogglePublishAsync(AppVersionRowVm? row)
    {
        if (row is null || !CanChangeStatus) return;
        var next = row.IsPublished ? AppVersionStatuses.Disabled : AppVersionStatuses.Published;
        if (!await _dialogs.ConfirmAsync(row.PublishToggleLabel, $"确定将 {row.PlatformLabel} {row.VersionDisplay} 变更为「{AppVersionStatuses.Label(next)}」吗？")) return;
        try
        {
            await _apiClient.UpdateAppVersionStatusAsync(row.Raw.Id, next);
            _onNotify($"版本 v{row.Raw.VersionName} 已变更为「{AppVersionStatuses.Label(next)}」", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("操作失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task DeleteRowAsync(AppVersionRowVm? row)
    {
        if (row is null || !CanDelete) return;
        if (!await _dialogs.ConfirmAsync("删除版本记录", $"确定删除版本 {row.VersionDisplay} 吗？", warning: true)) return;
        try
        {
            await _apiClient.RemoveAppVersionAsync(row.Raw.Id);
            _onNotify($"已删除版本 v{row.Raw.VersionName}", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("删除失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand] private Task PrevPageAsync() { if (!CanPrevPage) return Task.CompletedTask; CurrentPage--; return LoadAsync(); }
    [RelayCommand] private Task NextPageAsync() { if (!CanNextPage) return Task.CompletedTask; CurrentPage++; return LoadAsync(); }

    private async Task LoadAsync()
    {
        _loadCts?.Cancel(); _loadCts?.Dispose(); _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        IsLoading = true;
        try
        {
            var data = await _apiClient.GetAppVersionsAsync(new AppVersionPageQuery
            {
                Page = CurrentPage, Size = 20,
                Platform = string.IsNullOrWhiteSpace(SelectedPlatform?.Value) ? null : SelectedPlatform.Value,
                Status = string.IsNullOrWhiteSpace(SelectedStatus?.Value) ? null : SelectedStatus.Value,
                Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim()
            }, ct);
            if (ct.IsCancellationRequested) return;
            Versions.Clear();
            foreach (var v in data.List ?? []) Versions.Add(new AppVersionRowVm(v));
            TotalCount = data.Total;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _onNotify($"加载客户端版本失败：{ApiErrorFormatter.Format(ex)}", true); }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(TotalPages));
                OnPropertyChanged(nameof(PageSummary));
                OnPropertyChanged(nameof(CanPrevPage));
                OnPropertyChanged(nameof(CanNextPage));
            }
        }
    }

    public void Dispose() { _loadCts?.Cancel(); _loadCts?.Dispose(); }
}
