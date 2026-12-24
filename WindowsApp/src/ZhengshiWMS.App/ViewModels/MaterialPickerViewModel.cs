using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.App.ViewModels;

public sealed partial class SelectableMaterialRow : ObservableObject
{
    public MaterialItem Item { get; }
    public bool AlreadyInOrder { get; }

    [ObservableProperty] private bool _isSelected;

    public string Name => Item.Name;
    public string Model => Item.Model;
    public string Specification => Item.Specification;
    public string Unit => Item.Unit;
    public string Material => Item.Material;
    public string SurfaceTreatment => Item.SurfaceTreatment;
    public string StrengthGrade => Item.StrengthGrade;
    public string ExistingNote => AlreadyInOrder ? "已在单据中" : string.Empty;

    public SelectableMaterialRow(MaterialItem item, bool alreadyInOrder, bool preSelected)
    {
        Item = item;
        AlreadyInOrder = alreadyInOrder;
        _isSelected = preSelected;
    }
}

public sealed partial class MaterialPickerViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly HashSet<string> _existingIds;
    private readonly Dictionary<string, MaterialItem> _selectedMap = new(StringComparer.Ordinal);
    private CancellationTokenSource? _cts;

    public ObservableCollection<SelectableMaterialRow> Items { get; } = [];

    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterSpecification = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _statusText = "输入型号、名称或规格后按回车查询。";

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling((double)TotalCount / 20.0);
    public string PageSummary => $"共 {TotalCount} 条 · 第 {CurrentPage} / {TotalPages} 页";
    public int SelectedCount => _selectedMap.Count;
    public string ConfirmButtonText => SelectedCount > 0 ? $"确认加入已选 ({SelectedCount})" : "确认加入";

    public MaterialPickerViewModel(IWmsApiClient apiClient, IReadOnlySet<string>? existingIds = null)
    {
        _apiClient = apiClient;
        _existingIds = existingIds is not null
            ? new HashSet<string>(existingIds, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
    }

    public Task InitializeAsync() => LoadAsync();

    public IReadOnlyList<MaterialItem> GetConfirmedSelections() => _selectedMap.Values.ToList();

    [RelayCommand]
    private async Task QueryAsync()
    {
        CurrentPage = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        FilterModel = string.Empty;
        FilterName = string.Empty;
        FilterSpecification = string.Empty;
        CurrentPage = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (CurrentPage <= 1) return;
        CurrentPage--;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (CurrentPage >= TotalPages) return;
        CurrentPage++;
        await LoadAsync();
    }

    public void ToggleRow(SelectableMaterialRow row)
    {
        row.IsSelected = !row.IsSelected;
    }

    private async Task LoadAsync()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        IsLoading = true;
        StatusText = "正在查询全库物料……";

        try
        {
            var page = await _apiClient.GetMaterialsAsync(CurrentPage, 20, new MaterialQueryFilters
            {
                Model = FilterModel?.Trim(),
                Name = FilterName?.Trim(),
                Specification = FilterSpecification?.Trim()
            }, ct);
            if (ct.IsCancellationRequested) return;

            Items.Clear();
            foreach (var item in page.List)
            {
                var row = new SelectableMaterialRow(
                    item,
                    alreadyInOrder: _existingIds.Contains(item.Id),
                    preSelected: _selectedMap.ContainsKey(item.Id));
                row.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(SelectableMaterialRow.IsSelected))
                    {
                        if (row.IsSelected) _selectedMap[row.Item.Id] = row.Item;
                        else _selectedMap.Remove(row.Item.Id);
                        OnPropertyChanged(nameof(SelectedCount));
                        OnPropertyChanged(nameof(ConfirmButtonText));
                    }
                };
                Items.Add(row);
            }

            TotalCount = page.Total;
            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(PageSummary));
            StatusText = Items.Count == 0 ? "未匹配到物料，请调整筛选条件。" : "勾选需要的物料（支持翻页多选），点击右下角确认加入。";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusText = $"查询失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsLoading = false;
        }
    }
}
