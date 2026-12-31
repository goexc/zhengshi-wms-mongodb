using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public sealed class OperatingEntityRowVm
{
    public OperatingEntityItem Raw { get; }
    public OperatingEntityRowVm(OperatingEntityItem raw) => Raw = raw;
    public string Name => Raw.IsDefault ? $"{Raw.Name} [默认]" : Raw.Name;
    public string ShortCode => $"{(string.IsNullOrWhiteSpace(Raw.ShortName) ? "—" : Raw.ShortName)} / {(string.IsNullOrWhiteSpace(Raw.Code) ? "—" : Raw.Code)}";
    public string TaxpayerLabel => string.IsNullOrWhiteSpace(Raw.TaxpayerTypeLabel) ? TaxpayerTypes.Label(Raw.TaxpayerType) : Raw.TaxpayerTypeLabel;
    public string Usci => string.IsNullOrWhiteSpace(Raw.UnifiedSocialCreditIdentifier) ? "—" : Raw.UnifiedSocialCreditIdentifier;
    public string StatusLabel => OperatingEntityStatuses.Label(Raw.Status);
    public bool IsActive => !string.Equals(Raw.Status, OperatingEntityStatuses.Disabled, StringComparison.OrdinalIgnoreCase);
    public string ToggleLabel => IsActive ? "停用" : "启用";
    public bool CanSetDefault => !Raw.IsDefault && IsActive;
}

public sealed partial class AclOperatingEntityViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private CancellationTokenSource? _loadCts;

    public ObservableCollection<OperatingEntityRowVm> Entities { get; } = [];
    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanChangeStatus { get; }
    public bool CanSetDefault { get; }
    public bool CanDelete { get; }

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 个经营主体 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;

    public AclOperatingEntityViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;
        var btns = session.Permissions.Buttons;
        CanAdd = PermissionChecker.CanAddOperatingEntity(btns);
        CanEdit = PermissionChecker.CanEditOperatingEntity(btns);
        CanChangeStatus = PermissionChecker.CanChangeOperatingEntityStatus(btns);
        CanSetDefault = PermissionChecker.CanSetDefaultOperatingEntity(btns);
        CanDelete = PermissionChecker.CanDeleteOperatingEntity(btns);
    }

    public async Task OnNavigatedToAsync(NavigationRequest request) { if (Entities.Count == 0) await LoadAsync(); }
    public Task RefreshPageAsync() => LoadAsync();

    [RelayCommand] private async Task QueryAsync() { CurrentPage = 1; await LoadAsync(); }
    [RelayCommand] private async Task AddNewAsync() { if (CanAdd && await _dialogs.ShowOperatingEntityEditDialogAsync(null)) { _onNotify("经营主体已新增", false); await LoadAsync(); } }
    [RelayCommand] private async Task EditRowAsync(OperatingEntityRowVm? row) { if (row is not null && CanEdit && await _dialogs.ShowOperatingEntityEditDialogAsync(row.Raw)) { _onNotify($"主体「{row.Raw.Name}」已更新", false); await LoadAsync(); } }

    [RelayCommand]
    private async Task SetDefaultAsync(OperatingEntityRowVm? row)
    {
        if (row is null || !CanSetDefault || !row.CanSetDefault) return;
        try
        {
            await _apiClient.SetDefaultOperatingEntityAsync(row.Raw.Id);
            _onNotify($"已将「{row.Raw.Name}」设为默认经营主体", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("设置默认失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task ToggleStatusAsync(OperatingEntityRowVm? row)
    {
        if (row is null || !CanChangeStatus) return;
        var next = row.IsActive ? OperatingEntityStatuses.Disabled : OperatingEntityStatuses.Active;
        try
        {
            await _apiClient.UpdateOperatingEntityStatusAsync(row.Raw.Id, next);
            _onNotify($"主体「{row.Raw.Name}」状态已更新", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("变更状态失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task DeleteRowAsync(OperatingEntityRowVm? row)
    {
        if (row is null || !CanDelete) return;
        if (!await _dialogs.ConfirmAsync("删除经营主体", $"确定删除经营主体「{row.Raw.Name}」吗？已被历史单据引用的主体将无法删除。", warning: true)) return;
        try
        {
            await _apiClient.RemoveOperatingEntityAsync(row.Raw.Id);
            _onNotify($"主体「{row.Raw.Name}」已删除", false);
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
            var data = await _apiClient.GetOperatingEntitiesAsync(new OperatingEntityPageQuery
            {
                Page = CurrentPage, Size = 20, Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim()
            }, ct);
            if (ct.IsCancellationRequested) return;
            Entities.Clear();
            foreach (var e in data.List ?? []) Entities.Add(new OperatingEntityRowVm(e));
            TotalCount = data.Total;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _onNotify($"加载经营主体失败：{ApiErrorFormatter.Format(ex)}", true); }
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
