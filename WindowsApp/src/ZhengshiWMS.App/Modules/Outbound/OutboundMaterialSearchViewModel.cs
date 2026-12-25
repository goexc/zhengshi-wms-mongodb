using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.ViewModels;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.App.Modules.Outbound;

public sealed partial class OutboundMaterialSearchViewModel : ObservableObject, IDisposable
{
    public const int DefaultPageSize = 20;
    public const int DefaultDebounceMs = 280;

    private readonly IWmsApiClient _apiClient;
    private readonly Func<string, bool> _isMaterialPicked;
    private readonly Action<FrequentMaterialOptionVm> _onToggleItem;
    private readonly int _debounceMs;

    private List<OutboundCustomerMaterialItem> _allFrequent = [];
    private Dictionary<string, OutboundCustomerMaterialItem> _frequentById = new(StringComparer.Ordinal);
    private CancellationTokenSource? _debounceCts;
    private CancellationTokenSource? _queryCts;
    private bool _suppressFilterAutoSearch;
    private bool _manualFullCatalogBrowse;
    private bool _isStepActive;
    private bool _isFrequentLoading;
    private bool _hasLoadedFrequentForCustomer;
    private bool _disposed;

    public ObservableCollection<FrequentMaterialOptionVm> Items { get; } = [];

    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterSpecification = string.Empty;
    [ObservableProperty] private string _frequentLabel = "客户常拿";
    [ObservableProperty] private bool _isFullCatalogMode;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private bool _canInteract = true;

    public bool HasFilter =>
        !string.IsNullOrWhiteSpace(FilterModel)
        || !string.IsNullOrWhiteSpace(FilterName)
        || !string.IsNullOrWhiteSpace(FilterSpecification);

    public int FrequentCount => _allFrequent.Count;
    public bool HasFrequentMaterials => _allFrequent.Count > 0;
    public string FrequentTabText => FrequentCount > 0 ? $"{FrequentLabel} ({FrequentCount})" : FrequentLabel;
    public bool IsFrequentMode => !IsFullCatalogMode;

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling((double)TotalCount / DefaultPageSize);
    public bool ShowPaginationBar => IsFullCatalogMode && TotalCount > 0;
    public bool CanGoPrevious => IsFullCatalogMode && CanInteract && !IsLoading && CurrentPage > 1;
    public bool CanGoNext => IsFullCatalogMode && CanInteract && !IsLoading && CurrentPage < TotalPages;
    public string PageSummary => $"共 {TotalCount} 条 · 第 {CurrentPage} / {TotalPages} 页";

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool ShowLoadingOverlay => IsLoading && Items.Count == 0;
    public bool ShowErrorOverlay => !IsLoading && HasError && Items.Count == 0;
    public bool ShowEmptyState => !IsLoading && !HasError && Items.Count == 0;
    public bool ShowResetInEmpty => ShowEmptyState && HasFilter;
    public bool ShowBrowseFullInEmpty => ShowEmptyState && !IsFullCatalogMode && !HasFilter;

    public string ScopeHint
    {
        get
        {
            if (IsLoading)
            {
                return IsFullCatalogMode ? "正在全库查找货物…" : $"正在加载{FrequentLabel}…";
            }
            if (HasError)
            {
                return ErrorMessage;
            }
            if (!IsFullCatalogMode)
            {
                return FrequentCount > 0
                    ? $"{FrequentLabel}（{FrequentCount} 种）· 输入型号、名称或规格直接搜全库，点行即可选上"
                    : $"暂无{FrequentLabel}记录 · 输入型号、名称或规格可搜索全库货物";
            }
            if (HasFilter)
            {
                return $"全库查找结果 · 共 {TotalCount} 条 · 点击明细行或「+ 选上」直接加入右侧";
            }
            return FrequentCount == 0 && _hasLoadedFrequentForCustomer
                ? $"暂无{FrequentLabel}记录，已展示全库货物 · 共 {TotalCount} 条 · 点行即可选上"
                : $"全库货物 · 共 {TotalCount} 条 · 点击明细行或「+ 选上」直接加入右侧";
        }
    }

    public string EmptyStateText
    {
        get
        {
            if (HasFilter)
            {
                return "未在全库找到匹配货物\n请调整型号、名称或规格条件，或点击「清空」";
            }
            return IsFullCatalogMode
                ? "全库暂无货物档案"
                : $"暂无{FrequentLabel}记录\n可点击上方「全库货物」或直接输入型号、名称、规格查找";
        }
    }

    public OutboundMaterialSearchViewModel(
        IWmsApiClient apiClient,
        Func<string, bool> isMaterialPicked,
        Action<FrequentMaterialOptionVm> onToggleItem,
        int debounceMs = DefaultDebounceMs)
    {
        _apiClient = apiClient;
        _isMaterialPicked = isMaterialPicked;
        _onToggleItem = onToggleItem;
        _debounceMs = Math.Max(0, debounceMs);

        Items.CollectionChanged += (_, _) => NotifyDisplayOverlays();
    }

    partial void OnFilterModelChanged(string value) => HandleFilterTextChanged();
    partial void OnFilterNameChanged(string value) => HandleFilterTextChanged();
    partial void OnFilterSpecificationChanged(string value) => HandleFilterTextChanged();

    partial void OnFrequentLabelChanged(string value)
    {
        NotifyFrequentMeta();
        NotifyNavigationAndHints();
    }

    partial void OnIsFullCatalogModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsFrequentMode));
        NotifyNavigationAndHints();
    }

    partial void OnCurrentPageChanged(int value) => NotifyNavigationAndHints();
    partial void OnTotalCountChanged(long value) => NotifyNavigationAndHints();

    partial void OnIsLoadingChanged(bool value)
    {
        NotifyNavigationAndHints();
        NotifyDisplayOverlays();
    }

    partial void OnErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasError));
        NotifyNavigationAndHints();
        NotifyDisplayOverlays();
    }

    partial void OnCanInteractChanged(bool value) => NotifyNavigationAndHints();

    public void SetStepActive(bool isActive)
    {
        _isStepActive = isActive;
        if (isActive
            && !_isFrequentLoading
            && _hasLoadedFrequentForCustomer
            && _allFrequent.Count == 0
            && !HasFilter
            && !IsFullCatalogMode
            && Items.Count == 0)
        {
            _ = QueryFullCatalogCoreAsync(1);
        }
    }

    public void BeginCustomerFrequentLoad()
    {
        CancelPendingSearch();
        _manualFullCatalogBrowse = false;
        _isFrequentLoading = true;
        _hasLoadedFrequentForCustomer = false;
        _allFrequent.Clear();
        _frequentById.Clear();
        SetFiltersSilently(string.Empty, string.Empty, string.Empty);
        ErrorMessage = string.Empty;
        IsFullCatalogMode = false;
        CurrentPage = 1;
        TotalCount = 0;
        Items.Clear();
        IsLoading = true;
        NotifyFrequentMeta();
        NotifyNavigationAndHints();
        NotifyDisplayOverlays();
    }

    public void CompletePartnerFrequentLoad(IReadOnlyList<InboundPartnerMaterialItem> items, bool succeeded = true)
    {
        var converted = items.Select(pm => new OutboundCustomerMaterialItem
        {
            MaterialId = pm.MaterialId,
            Name = pm.Name,
            Model = pm.Model,
            Specification = pm.Specification,
            Unit = pm.Unit,
            Material = pm.Material,
            SurfaceTreatment = pm.SurfaceTreatment,
            StrengthGrade = pm.StrengthGrade,
            LastDeliveryTime = pm.LastInboundTime,
            DeliveryCount = pm.InboundCount
        }).ToList();
        CompleteCustomerFrequentLoad(converted, succeeded);
    }

    public void CompleteCustomerFrequentLoad(IReadOnlyList<OutboundCustomerMaterialItem> items, bool succeeded = true)
    {
        _isFrequentLoading = false;
        _hasLoadedFrequentForCustomer = succeeded;
        _allFrequent = items.ToList();
        _frequentById = new Dictionary<string, OutboundCustomerMaterialItem>(StringComparer.Ordinal);
        foreach (var item in _allFrequent)
        {
            if (!string.IsNullOrWhiteSpace(item.MaterialId) && !_frequentById.ContainsKey(item.MaterialId))
            {
                _frequentById[item.MaterialId] = item;
            }
        }

        NotifyFrequentMeta();

        if (!HasFilter && !_manualFullCatalogBrowse)
        {
            if (_allFrequent.Count > 0)
            {
                IsFullCatalogMode = false;
                ErrorMessage = string.Empty;
                IsLoading = false;
                RenderFrequentItems();
                NotifyNavigationAndHints();
                NotifyDisplayOverlays();
                return;
            }

            if (_isStepActive && Items.Count == 0)
            {
                _ = QueryFullCatalogCoreAsync(1);
                return;
            }
        }

        IsLoading = false;
        NotifyNavigationAndHints();
        NotifyDisplayOverlays();
    }

    public void ClearForNoCustomer()
    {
        CancelPendingSearch();
        _manualFullCatalogBrowse = false;
        _isFrequentLoading = false;
        _hasLoadedFrequentForCustomer = false;
        _allFrequent.Clear();
        _frequentById.Clear();
        SetFiltersSilently(string.Empty, string.Empty, string.Empty);
        ErrorMessage = string.Empty;
        IsLoading = false;
        IsFullCatalogMode = false;
        CurrentPage = 1;
        TotalCount = 0;
        Items.Clear();
        NotifyFrequentMeta();
        NotifyNavigationAndHints();
        NotifyDisplayOverlays();
    }

    public void ResetFiltersToDefault()
    {
        CancelPendingSearch();
        _manualFullCatalogBrowse = false;
        SetFiltersSilently(string.Empty, string.Empty, string.Empty);
        ErrorMessage = string.Empty;
        IsLoading = false;
        if (_allFrequent.Count > 0)
        {
            IsFullCatalogMode = false;
            CurrentPage = 1;
            TotalCount = 0;
            RenderFrequentItems();
        }
        else
        {
            IsFullCatalogMode = false;
            CurrentPage = 1;
            TotalCount = 0;
            Items.Clear();
        }
        NotifyNavigationAndHints();
        NotifyDisplayOverlays();
    }

    public void SyncPickedFlags(IReadOnlySet<string> pickedIds)
    {
        foreach (var opt in Items)
        {
            opt.IsPicked = pickedIds.Contains(opt.MaterialId);
        }
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        if (!CanInteract) return;
        CancelDebounce();
        if (!HasFilter)
        {
            _manualFullCatalogBrowse = true;
        }
        await QueryFullCatalogCoreAsync(1);
    }

    [RelayCommand]
    private async Task ResetFiltersAsync()
    {
        if (!CanInteract) return;
        CancelPendingSearch();
        SetFiltersSilently(string.Empty, string.Empty, string.Empty);
        ErrorMessage = string.Empty;

        if (!_manualFullCatalogBrowse && _allFrequent.Count > 0)
        {
            IsLoading = false;
            IsFullCatalogMode = false;
            CurrentPage = 1;
            TotalCount = 0;
            RenderFrequentItems();
            NotifyNavigationAndHints();
            NotifyDisplayOverlays();
            return;
        }

        await QueryFullCatalogCoreAsync(1);
    }

    [RelayCommand]
    private void SwitchToFrequent()
    {
        if (!CanInteract) return;
        CancelPendingSearch();
        _manualFullCatalogBrowse = false;
        SetFiltersSilently(string.Empty, string.Empty, string.Empty);
        ErrorMessage = string.Empty;
        IsLoading = false;
        IsFullCatalogMode = false;
        CurrentPage = 1;
        TotalCount = 0;
        RenderFrequentItems();
        NotifyNavigationAndHints();
        NotifyDisplayOverlays();
    }

    [RelayCommand]
    private async Task SwitchToFullCatalogAsync()
    {
        if (!CanInteract) return;
        CancelDebounce();
        _manualFullCatalogBrowse = true;
        await QueryFullCatalogCoreAsync(1);
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (!CanGoPrevious) return;
        await QueryFullCatalogCoreAsync(CurrentPage - 1);
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (!CanGoNext) return;
        await QueryFullCatalogCoreAsync(CurrentPage + 1);
    }

    [RelayCommand]
    private void ToggleItem(FrequentMaterialOptionVm? option)
    {
        if (option is null || !CanInteract) return;
        _onToggleItem(option);
    }

    private void HandleFilterTextChanged()
    {
        OnPropertyChanged(nameof(HasFilter));
        NotifyNavigationAndHints();
        NotifyDisplayOverlays();
        if (_suppressFilterAutoSearch || _disposed) return;

        CancelDebounce();

        if (!HasFilter)
        {
            if (!_manualFullCatalogBrowse && _allFrequent.Count > 0)
            {
                CancelQuery();
                ErrorMessage = string.Empty;
                IsLoading = false;
                IsFullCatalogMode = false;
                CurrentPage = 1;
                TotalCount = 0;
                RenderFrequentItems();
                NotifyNavigationAndHints();
                NotifyDisplayOverlays();
                return;
            }
        }

        _ = ScheduleDebouncedFullCatalogQueryAsync();
    }

    private async Task ScheduleDebouncedFullCatalogQueryAsync()
    {
        var cts = new CancellationTokenSource();
        _debounceCts = cts;
        var ct = cts.Token;

        try
        {
            if (_debounceMs > 0)
            {
                await Task.Delay(_debounceMs, ct);
            }
            if (ct.IsCancellationRequested || _disposed) return;
            await QueryFullCatalogCoreAsync(1);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task QueryFullCatalogCoreAsync(int page)
    {
        if (_disposed) return;
        CancelQuery();
        var cts = new CancellationTokenSource();
        _queryCts = cts;
        var ct = cts.Token;

        IsFullCatalogMode = true;
        CurrentPage = Math.Max(1, page);
        ErrorMessage = string.Empty;
        IsLoading = true;
        NotifyNavigationAndHints();
        NotifyDisplayOverlays();

        var modelFilter = FilterModel?.Trim();
        var nameFilter = FilterName?.Trim();
        var specFilter = FilterSpecification?.Trim();
        var hasFilterNow = !string.IsNullOrEmpty(modelFilter)
            || !string.IsNullOrEmpty(nameFilter)
            || !string.IsNullOrEmpty(specFilter);

        try
        {
            var pageData = await _apiClient.GetMaterialsAsync(CurrentPage, DefaultPageSize, new MaterialQueryFilters
            {
                Model = string.IsNullOrEmpty(modelFilter) ? null : modelFilter,
                Name = string.IsNullOrEmpty(nameFilter) ? null : nameFilter,
                Specification = string.IsNullOrEmpty(specFilter) ? null : specFilter
            }, ct);
            if (ct.IsCancellationRequested || _disposed) return;

            var apiItems = pageData.List ?? [];
            var resultRows = new List<FrequentMaterialOptionVm>(apiItems.Count + 4);
            var addedIds = new HashSet<string>(StringComparer.Ordinal);

            // 第 1 页带条件查找时，将命中的该客户常拿货物置顶并标注「常拿」
            if (CurrentPage == 1 && hasFilterNow && pageData.Total > 0 && _allFrequent.Count > 0)
            {
                var apiById = new Dictionary<string, MaterialItem>(StringComparer.Ordinal);
                foreach (var mat in apiItems)
                {
                    if (!string.IsNullOrWhiteSpace(mat.Id) && !apiById.ContainsKey(mat.Id))
                    {
                        apiById[mat.Id] = mat;
                    }
                }

                foreach (var freq in _allFrequent)
                {
                    if (!MatchesFilters(freq, modelFilter, nameFilter, specFilter)) continue;
                    if (string.IsNullOrWhiteSpace(freq.MaterialId) || !addedIds.Add(freq.MaterialId)) continue;

                    if (apiById.TryGetValue(freq.MaterialId, out var fullMat))
                    {
                        resultRows.Add(new FrequentMaterialOptionVm(fullMat, _isMaterialPicked(fullMat.Id), freq.DeliveryCount));
                    }
                    else
                    {
                        resultRows.Add(new FrequentMaterialOptionVm(freq, _isMaterialPicked(freq.MaterialId)));
                    }
                }
            }

            foreach (var mat in apiItems)
            {
                if (string.IsNullOrWhiteSpace(mat.Id) || !addedIds.Add(mat.Id)) continue;
                var deliveryCount = _frequentById.TryGetValue(mat.Id, out var freq) ? freq.DeliveryCount : 0;
                resultRows.Add(new FrequentMaterialOptionVm(mat, _isMaterialPicked(mat.Id), deliveryCount));
            }

            Items.Clear();
            foreach (var row in resultRows)
            {
                Items.Add(row);
            }
            TotalCount = pageData.Total;
            ErrorMessage = string.Empty;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                Items.Clear();
                TotalCount = 0;
                ErrorMessage = $"全库查找失败：{ApiErrorFormatter.Format(ex)}";
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested && !_disposed)
            {
                IsLoading = false;
                NotifyNavigationAndHints();
                NotifyDisplayOverlays();
            }
        }
    }

    private void RenderFrequentItems()
    {
        Items.Clear();
        foreach (var item in _allFrequent)
        {
            Items.Add(new FrequentMaterialOptionVm(item, _isMaterialPicked(item.MaterialId)));
        }
    }

    private static bool MatchesFilters(OutboundCustomerMaterialItem item, string? model, string? name, string? spec)
    {
        if (!string.IsNullOrEmpty(model)
            && !item.Model.Contains(model, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!string.IsNullOrEmpty(name)
            && !item.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!string.IsNullOrEmpty(spec)
            && !item.Specification.Contains(spec, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return true;
    }

    private void SetFiltersSilently(string model, string name, string spec)
    {
        _suppressFilterAutoSearch = true;
        try
        {
            FilterModel = model;
            FilterName = name;
            FilterSpecification = spec;
        }
        finally
        {
            _suppressFilterAutoSearch = false;
        }
        OnPropertyChanged(nameof(HasFilter));
    }

    private void NotifyFrequentMeta()
    {
        OnPropertyChanged(nameof(FrequentCount));
        OnPropertyChanged(nameof(HasFrequentMaterials));
        OnPropertyChanged(nameof(FrequentTabText));
    }

    private void NotifyNavigationAndHints()
    {
        OnPropertyChanged(nameof(TotalPages));
        OnPropertyChanged(nameof(ShowPaginationBar));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(PageSummary));
        OnPropertyChanged(nameof(ScopeHint));
        OnPropertyChanged(nameof(EmptyStateText));
    }

    private void NotifyDisplayOverlays()
    {
        OnPropertyChanged(nameof(ShowLoadingOverlay));
        OnPropertyChanged(nameof(ShowErrorOverlay));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowResetInEmpty));
        OnPropertyChanged(nameof(ShowBrowseFullInEmpty));
    }

    private void CancelDebounce()
    {
        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        _debounceCts = null;
    }

    private void CancelQuery()
    {
        _queryCts?.Cancel();
        _queryCts?.Dispose();
        _queryCts = null;
    }

    private void CancelPendingSearch()
    {
        CancelDebounce();
        CancelQuery();
    }

    public void Dispose()
    {
        _disposed = true;
        CancelPendingSearch();
    }
}
