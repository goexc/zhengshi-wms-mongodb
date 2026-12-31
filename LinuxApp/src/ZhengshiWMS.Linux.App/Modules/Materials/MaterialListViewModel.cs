using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Materials;

public sealed partial class MaterialListViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private CancellationTokenSource? _loadCts;

    public ObservableCollection<MaterialItem> Items { get; } = [];

    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _filterSpec = string.Empty;
    [ObservableProperty] private string _filterMaterial = string.Empty;
    [ObservableProperty] private string _filterSurface = string.Empty;
    [ObservableProperty] private string _filterStrength = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _summaryText = "正在加载物料清单……";

    public bool CanEdit { get; }
    public bool CanDelete { get; }
    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 种物料 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;
    public bool IsEmpty => !IsLoading && Items.Count == 0;

    public MaterialListViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;
        var btns = session.Permissions.Buttons;
        CanEdit = PermissionChecker.CanEditMaterial(btns);
        CanDelete = PermissionChecker.CanDeleteMaterial(btns);
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (Items.Count == 0) await LoadAsync();
    }

    public Task RefreshPageAsync() => LoadAsync();

    [RelayCommand] private async Task QueryAsync() { CurrentPage = 1; await LoadAsync(); }

    [RelayCommand]
    private async Task ResetAsync()
    {
        FilterName = string.Empty;
        FilterModel = string.Empty;
        FilterSpec = string.Empty;
        FilterMaterial = string.Empty;
        FilterSurface = string.Empty;
        FilterStrength = string.Empty;
        CurrentPage = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AddNewAsync()
    {
        if (!CanEdit) return;
        if (await _dialogs.ShowMaterialEditDialogAsync(null)) { _onNotify("已新增物料档案", false); await LoadAsync(); }
    }

    [RelayCommand]
    private async Task EditItemAsync(MaterialItem? item)
    {
        if (item is null || !CanEdit) return;
        if (await _dialogs.ShowMaterialEditDialogAsync(item)) { _onNotify($"已更新物料「{item.Model}」", false); await LoadAsync(); }
    }

    [RelayCommand]
    private Task ViewPricesAsync(MaterialItem? item)
        => item is null ? Task.CompletedTask : _dialogs.ShowMaterialPricesDialogAsync(item, CanEdit);

    [RelayCommand]
    private async Task DeleteItemAsync(MaterialItem? item)
    {
        if (item is null || !CanDelete) return;
        if (!await _dialogs.ConfirmAsync("删除物料", $"确定删除物料「{item.Model} · {item.Name}」吗？已被历史单据引用的物料将由后端拦截。", warning: true)) return;
        try
        {
            await _apiClient.RemoveMaterialAsync(item.Id);
            _onNotify($"已删除物料「{item.Model}」", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("删除物料失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand] private Task PrevPageAsync() { if (!CanPrevPage) return Task.CompletedTask; CurrentPage--; return LoadAsync(); }
    [RelayCommand] private Task NextPageAsync() { if (!CanNextPage) return Task.CompletedTask; CurrentPage++; return LoadAsync(); }

    private async Task LoadAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsLoading = true;
        SummaryText = "正在查询物料清单……";
        try
        {
            var data = await _apiClient.GetMaterialsAsync(CurrentPage, 20, new MaterialQueryFilters
            {
                Name = string.IsNullOrWhiteSpace(FilterName) ? null : FilterName.Trim(),
                Model = string.IsNullOrWhiteSpace(FilterModel) ? null : FilterModel.Trim(),
                Specification = string.IsNullOrWhiteSpace(FilterSpec) ? null : FilterSpec.Trim(),
                Material = string.IsNullOrWhiteSpace(FilterMaterial) ? null : FilterMaterial.Trim(),
                SurfaceTreatment = string.IsNullOrWhiteSpace(FilterSurface) ? null : FilterSurface.Trim(),
                StrengthGrade = string.IsNullOrWhiteSpace(FilterStrength) ? null : FilterStrength.Trim()
            }, ct);
            if (ct.IsCancellationRequested) return;

            Items.Clear();
            foreach (var m in data.List ?? []) Items.Add(m);
            TotalCount = data.Total;
            SummaryText = Items.Count == 0 ? "暂无符合条件的物料。" : $"已加载 {Items.Count} 种（共 {TotalCount} 种物料）";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SummaryText = $"查询失败：{ApiErrorFormatter.Format(ex)}"; _onNotify(SummaryText, true); }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(TotalPages));
                OnPropertyChanged(nameof(PageSummary));
                OnPropertyChanged(nameof(CanPrevPage));
                OnPropertyChanged(nameof(CanNextPage));
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    public void Dispose() { _loadCts?.Cancel(); _loadCts?.Dispose(); }
}
