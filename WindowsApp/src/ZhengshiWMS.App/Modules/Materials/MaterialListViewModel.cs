using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Materials;

public sealed class MaterialRowVm
{
    public MaterialRowVm(MaterialItem item, IWmsApiClient apiClient)
    {
        Item = item;
        HasImage = !string.IsNullOrWhiteSpace(item.Image);
        ThumbUrl = HasImage ? apiClient.BuildImageUrl(item.Image, "_148x148") : string.Empty;

        var orderedPrices = (item.Prices ?? [])
            .OrderByDescending(p => p.Since)
            .ToList();
        PriceCount = orderedPrices.Count;
        if (orderedPrices.Count > 0)
        {
            var latest = orderedPrices[0];
            var shortCustomer = MaterialQuoteCalculator.ShortenPartnerName(latest.CustomerName);
            LatestPriceText = string.IsNullOrWhiteSpace(shortCustomer)
                ? $"¥ {MaterialQuoteCalculator.FormatPrice3(latest.Price)}"
                : $"¥ {MaterialQuoteCalculator.FormatPrice3(latest.Price)} · {shortCustomer}";
            PriceButtonText = $"共 {orderedPrices.Count} 条 · 管理";
        }
        else
        {
            LatestPriceText = "暂无定价";
            PriceButtonText = "查看历史价";
        }

        SafetyStockText = string.IsNullOrWhiteSpace(item.Unit)
            ? item.Quantity.ToString("0.###")
            : $"{item.Quantity:0.###} {item.Unit}";
        CreatedAtText = BeijingTime.FormatDateTime(item.CreatedAt);
        UpdatedAtText = BeijingTime.FormatDateTime(item.UpdatedAt);
    }

    public MaterialItem Item { get; }
    public string Id => Item.Id;
    public string Image => Item.Image;
    public bool HasImage { get; }
    public string ThumbUrl { get; }
    public string Model => string.IsNullOrWhiteSpace(Item.Model) ? "-" : Item.Model;
    public string Name => Item.Name;
    public string Specification => string.IsNullOrWhiteSpace(Item.Specification) ? "—" : Item.Specification;
    public string Unit => string.IsNullOrWhiteSpace(Item.Unit) ? "-" : Item.Unit;
    public string Material => string.IsNullOrWhiteSpace(Item.Material) ? "—" : Item.Material;
    public string SurfaceTreatment => string.IsNullOrWhiteSpace(Item.SurfaceTreatment) ? "—" : Item.SurfaceTreatment;
    public string StrengthGrade => string.IsNullOrWhiteSpace(Item.StrengthGrade) ? "—" : Item.StrengthGrade;
    public string SafetyStockText { get; }
    public string CreatorName => string.IsNullOrWhiteSpace(Item.CreatorName) ? "-" : Item.CreatorName;
    public string Remark => string.IsNullOrWhiteSpace(Item.Remark) ? "—" : Item.Remark;
    public string CreatedAtText { get; }
    public string UpdatedAtText { get; }
    public int PriceCount { get; }
    public string LatestPriceText { get; }
    public string PriceButtonText { get; }
}

public sealed partial class MaterialListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _notify;
    private bool _initialized;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _filterSpecification = string.Empty;
    [ObservableProperty] private string _filterMaterial = string.Empty;
    [ObservableProperty] private string _filterSurfaceTreatment = string.Empty;
    [ObservableProperty] private string _filterStrengthGrade = string.Empty;
    [ObservableProperty] private bool _showMoreFilters;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private MaterialRowVm? _selectedRow;

    public ObservableCollection<MaterialRowVm> Items { get; } = [];

    public bool CanEdit { get; }
    public bool CanDelete { get; }
    public bool HasSelectedRow => SelectedRow is not null;

    partial void OnSelectedRowChanged(MaterialRowVm? value) => OnPropertyChanged(nameof(HasSelectedRow));

    public string MoreFiltersButtonText
    {
        get
        {
            var count = 0;
            if (!string.IsNullOrWhiteSpace(FilterMaterial)) count++;
            if (!string.IsNullOrWhiteSpace(FilterSurfaceTreatment)) count++;
            if (!string.IsNullOrWhiteSpace(FilterStrengthGrade)) count++;
            var baseText = ShowMoreFilters ? "收起更多筛选" : "更多筛选";
            return count > 0 ? $"{baseText} ({count})" : baseText;
        }
    }

    public MaterialListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _notify = notify;

        var buttons = session.Permissions.Buttons;
        CanEdit = PermissionChecker.CanEditMaterial(buttons);
        CanDelete = PermissionChecker.CanDeleteMaterial(buttons);
    }

    partial void OnShowMoreFiltersChanged(bool value) => OnPropertyChanged(nameof(MoreFiltersButtonText));
    partial void OnFilterMaterialChanged(string value) => OnPropertyChanged(nameof(MoreFiltersButtonText));
    partial void OnFilterSurfaceTreatmentChanged(string value) => OnPropertyChanged(nameof(MoreFiltersButtonText));
    partial void OnFilterStrengthGradeChanged(string value) => OnPropertyChanged(nameof(MoreFiltersButtonText));

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_initialized)
        {
            _initialized = true;
            await LoadPageAsync(1);
        }
    }

    public async Task RefreshPageAsync()
    {
        await LoadPageAsync(CurrentPage);
    }

    [RelayCommand]
    public Task QueryAsync() => LoadPageAsync(1);

    [RelayCommand]
    private async Task ResetAsync()
    {
        FilterName = string.Empty;
        FilterModel = string.Empty;
        FilterSpecification = string.Empty;
        FilterMaterial = string.Empty;
        FilterSurfaceTreatment = string.Empty;
        FilterStrengthGrade = string.Empty;
        await LoadPageAsync(1);
    }

    [RelayCommand]
    private void ToggleMoreFilters() => ShowMoreFilters = !ShowMoreFilters;

    public async Task LoadPageAsync(int page)
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var safePage = Math.Max(1, page);
            var filters = new MaterialQueryFilters
            {
                Name = string.IsNullOrWhiteSpace(FilterName) ? null : FilterName.Trim(),
                Model = string.IsNullOrWhiteSpace(FilterModel) ? null : FilterModel.Trim(),
                Specification = string.IsNullOrWhiteSpace(FilterSpecification) ? null : FilterSpecification.Trim(),
                Material = string.IsNullOrWhiteSpace(FilterMaterial) ? null : FilterMaterial.Trim(),
                SurfaceTreatment = string.IsNullOrWhiteSpace(FilterSurfaceTreatment) ? null : FilterSurfaceTreatment.Trim(),
                StrengthGrade = string.IsNullOrWhiteSpace(FilterStrengthGrade) ? null : FilterStrengthGrade.Trim()
            };

            var data = await _apiClient.GetMaterialsAsync(safePage, PageSize, filters);
            CurrentPage = safePage;
            TotalCount = data.Total;
            Items.Clear();
            foreach (var item in data.List)
            {
                Items.Add(new MaterialRowVm(item, _apiClient));
            }
            SelectedRow = Items.FirstOrDefault();
            _notify($"物料清单已加载：共 {TotalCount} 条（当前第 {CurrentPage} 页）", false);
        }
        catch (Exception ex)
        {
            _notify($"加载物料清单失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (_dialogs.ShowMaterialEditorDialog(editingMaterial: null))
        {
            await LoadPageAsync(1);
        }
    }

    [RelayCommand]
    private async Task EditAsync(MaterialRowVm? row)
    {
        if (!CanEdit || row is null) return;
        if (_dialogs.ShowMaterialEditorDialog(editingMaterial: row.Item))
        {
            await LoadPageAsync(CurrentPage);
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(MaterialRowVm? row)
    {
        if (!CanDelete || row is null) return;
        if (!_dialogs.Confirm("删除物料", $"确定删除物料「{row.Name}（{row.Model}）」吗？\r\n若该物料已被出入库单、报价单、交付记录或计划引用，系统将拦截删除。", warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.RemoveMaterialAsync(row.Id);
            _notify($"已删除物料「{row.Name}」", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task ManagePricesAsync(MaterialRowVm? row)
    {
        if (row is null) return;
        if (_dialogs.ShowMaterialPriceManagerDialog(row.Item))
        {
            await LoadPageAsync(CurrentPage);
        }
    }

    [RelayCommand]
    private async Task PreviewImageAsync(MaterialRowVm? row)
    {
        var target = row ?? SelectedRow;
        if (target is null || !target.HasImage) return;
        await _dialogs.OpenAttachmentAsync(target.Image, [target.Image]);
    }
}
