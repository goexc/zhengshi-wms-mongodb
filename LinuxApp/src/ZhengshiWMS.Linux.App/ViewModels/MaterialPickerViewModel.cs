using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Linux.App.ViewModels;

public sealed partial class MaterialPickItemVm : ObservableObject
{
    public MaterialItem Raw { get; }
    [ObservableProperty] private bool _isSelected;

    public string Name => Raw.Name;
    public string Model => Raw.Model;
    public string Specification => Raw.Specification;
    public string Unit => Raw.Unit;
    public string CraftSummary => string.Join(" / ", new[] { Raw.Material, Raw.SurfaceTreatment, Raw.StrengthGrade }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public MaterialPickItemVm(MaterialItem raw, bool isSelected)
    {
        Raw = raw;
        _isSelected = isSelected;
    }
}

public sealed partial class MaterialPickerViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly Dictionary<string, MaterialItem> _picked = new(StringComparer.Ordinal);

    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterSpec = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _statusText = "正在加载全库物料……";

    public ObservableCollection<MaterialPickItemVm> Items { get; } = [];
    public int PickedCount => _picked.Count;
    public string ConfirmButtonText => PickedCount > 0 ? $"确认加入（已选 {PickedCount} 项）" : "请先勾选物料";
    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling((double)TotalCount / 20.0);
    public string PageSummary => $"共 {TotalCount} 条 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrev => !IsLoading && CurrentPage > 1;
    public bool CanNext => !IsLoading && CurrentPage < TotalPages;

    public event Action<IReadOnlyList<MaterialItem>?>? RequestClose;

    public MaterialPickerViewModel(IWmsApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public Task InitializeAsync() => QueryPageAsync(1);

    [RelayCommand]
    private Task SearchAsync() => QueryPageAsync(1);

    [RelayCommand]
    private Task PrevPageAsync() => CanPrev ? QueryPageAsync(CurrentPage - 1) : Task.CompletedTask;

    [RelayCommand]
    private Task NextPageAsync() => CanNext ? QueryPageAsync(CurrentPage + 1) : Task.CompletedTask;

    [RelayCommand]
    private void ToggleRow(MaterialPickItemVm? row)
    {
        if (row is null) return;
        row.IsSelected = !row.IsSelected;
        SyncPicked(row);
    }

    public void SyncPicked(MaterialPickItemVm row)
    {
        if (row.IsSelected)
        {
            _picked[row.Raw.Id] = row.Raw;
        }
        else
        {
            _picked.Remove(row.Raw.Id);
        }
        OnPropertyChanged(nameof(PickedCount));
        OnPropertyChanged(nameof(ConfirmButtonText));
    }

    [RelayCommand]
    private void Confirm() => RequestClose?.Invoke(_picked.Values.ToList());

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(null);

    private async Task QueryPageAsync(int page)
    {
        IsLoading = true;
        OnPropertyChanged(nameof(CanPrev));
        OnPropertyChanged(nameof(CanNext));
        StatusText = "正在查询全库物料……";
        try
        {
            CurrentPage = Math.Max(1, page);
            var res = await _apiClient.GetMaterialsAsync(CurrentPage, 20, new MaterialQueryFilters
            {
                Model = string.IsNullOrWhiteSpace(FilterModel) ? null : FilterModel.Trim(),
                Name = string.IsNullOrWhiteSpace(FilterName) ? null : FilterName.Trim(),
                Specification = string.IsNullOrWhiteSpace(FilterSpec) ? null : FilterSpec.Trim()
            });
            Items.Clear();
            foreach (var m in res.List ?? [])
            {
                var vm = new MaterialPickItemVm(m, _picked.ContainsKey(m.Id));
                vm.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(MaterialPickItemVm.IsSelected))
                    {
                        SyncPicked(vm);
                    }
                };
                Items.Add(vm);
            }
            TotalCount = res.Total;
            StatusText = $"已加载 {Items.Count} 项，勾选后点击「确认加入」。";
        }
        catch (Exception ex)
        {
            StatusText = $"查询失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(PageSummary));
            OnPropertyChanged(nameof(CanPrev));
            OnPropertyChanged(nameof(CanNext));
        }
    }
}
