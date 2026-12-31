using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

public sealed record VoucherBadgeVm(string Text, IBrush Background, IBrush Foreground, IBrush Border);

public sealed record VoucherAnnexItemVm(int Index, string Key, string FileName, IReadOnlyList<string> AllKeys, string DocumentCode);

public sealed partial class RecentCustomerOptionVm : ObservableObject
{
    public OutboundRecentCustomerItem Raw { get; }
    [ObservableProperty] private bool _isSelected;

    public string CustomerId => Raw.CustomerId;
    public string CustomerName => Raw.CustomerName;
    public string MetaText => $"{Raw.OrderCount} 单 · {BeijingTime.FormatDate(Raw.LastCreatedAt)}";

    public RecentCustomerOptionVm(OutboundRecentCustomerItem raw, bool isSelected = false)
    {
        Raw = raw;
        _isSelected = isSelected;
    }
}

public sealed partial class FrequentMaterialOptionVm : ObservableObject
{
    public string MaterialId { get; }
    public string Name { get; }
    public string Model { get; }
    public string Specification { get; }
    public string Unit { get; }
    public long DeliveryCount { get; }
    public MaterialItem MaterialSnapshot { get; }

    [ObservableProperty] private bool _isPicked;

    public bool IsFrequent => DeliveryCount > 0;
    public string FrequentTag => DeliveryCount > 0 ? $"常拿 {DeliveryCount} 次" : string.Empty;
    public string PrimaryDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SecondaryDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";
    public string ActionText => IsPicked ? "✓ 已选" : "+ 选上";

    partial void OnIsPickedChanged(bool value) => OnPropertyChanged(nameof(ActionText));

    public FrequentMaterialOptionVm(OutboundCustomerMaterialItem freq, bool isPicked)
    {
        MaterialId = freq.MaterialId;
        Name = freq.Name;
        Model = freq.Model;
        Specification = freq.Specification;
        Unit = freq.Unit;
        DeliveryCount = freq.DeliveryCount;
        IsPicked = isPicked;
        MaterialSnapshot = new MaterialItem
        {
            Id = freq.MaterialId,
            Name = freq.Name,
            Model = freq.Model,
            Specification = freq.Specification,
            Unit = freq.Unit,
            Material = freq.Material,
            SurfaceTreatment = freq.SurfaceTreatment,
            StrengthGrade = freq.StrengthGrade
        };
    }

    public FrequentMaterialOptionVm(MaterialItem mat, bool isPicked, long deliveryCount = 0)
    {
        MaterialId = mat.Id;
        Name = mat.Name;
        Model = mat.Model;
        Specification = mat.Specification;
        Unit = mat.Unit;
        DeliveryCount = deliveryCount;
        IsPicked = isPicked;
        MaterialSnapshot = mat;
    }
}

public sealed partial class OutboundMaterialSearchViewModel : ObservableObject, IDisposable
{
    public const int DefaultPageSize = 20;
    public const int DefaultDebounceMs = 260;

    private readonly IWmsApiClient _apiClient;
    private readonly Func<string, bool> _isMaterialPicked;
    private readonly Action<FrequentMaterialOptionVm> _onToggleItem;

    private List<OutboundCustomerMaterialItem> _allFrequent = [];
    private Dictionary<string, OutboundCustomerMaterialItem> _frequentById = new(StringComparer.Ordinal);
    private CancellationTokenSource? _debounceCts;
    private CancellationTokenSource? _queryCts;
    private bool _suppressAutoSearch;
    private bool _manualFullCatalog;
    private bool _isStepActive;
    private bool _isFrequentLoading;
    private bool _hasLoadedFrequent;
    private bool _disposed;

    public ObservableCollection<FrequentMaterialOptionVm> Items { get; } = [];

    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterSpecification = string.Empty;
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
    public string FrequentTabText => FrequentCount > 0 ? $"客户常拿 ({FrequentCount})" : "客户常拿";
    public bool IsFrequentMode => !IsFullCatalogMode;
    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling((double)TotalCount / DefaultPageSize);
    public bool ShowPaginationBar => IsFullCatalogMode && TotalCount > 0;
    public bool CanGoPrevious => IsFullCatalogMode && CanInteract && !IsLoading && CurrentPage > 1;
    public bool CanGoNext => IsFullCatalogMode && CanInteract && !IsLoading && CurrentPage < TotalPages;
    public string PageSummary => $"共 {TotalCount} 条 · 第 {CurrentPage} / {TotalPages} 页";

    public string ScopeHint
    {
        get
        {
            if (IsLoading) return IsFullCatalogMode ? "正在全库查找货物…" : "正在加载客户常拿…";
            if (!string.IsNullOrWhiteSpace(ErrorMessage)) return ErrorMessage;
            if (!IsFullCatalogMode)
            {
                return FrequentCount > 0
                    ? $"客户常拿（{FrequentCount} 种）· 输入型号/名称/规格可直搜全库，点击即可加入右侧"
                    : "暂无常拿记录 · 输入型号/名称/规格或点「全库货物」查找";
            }
            return $"全库货物 · 共 {TotalCount} 条（命中常拿自动置顶）· 点击即可加入右侧";
        }
    }

    public OutboundMaterialSearchViewModel(
        IWmsApiClient apiClient,
        Func<string, bool> isMaterialPicked,
        Action<FrequentMaterialOptionVm> onToggleItem)
    {
        _apiClient = apiClient;
        _isMaterialPicked = isMaterialPicked;
        _onToggleItem = onToggleItem;
    }

    partial void OnFilterModelChanged(string value) => HandleFilterChanged();
    partial void OnFilterNameChanged(string value) => HandleFilterChanged();
    partial void OnFilterSpecificationChanged(string value) => HandleFilterChanged();
    partial void OnIsFullCatalogModeChanged(bool value) { OnPropertyChanged(nameof(IsFrequentMode)); NotifyMeta(); }
    partial void OnCurrentPageChanged(int value) => NotifyMeta();
    partial void OnTotalCountChanged(long value) => NotifyMeta();
    partial void OnIsLoadingChanged(bool value) => NotifyMeta();
    partial void OnErrorMessageChanged(string value) => NotifyMeta();
    partial void OnCanInteractChanged(bool value) => NotifyMeta();

    public void SetStepActive(bool isActive)
    {
        _isStepActive = isActive;
        if (isActive && !_isFrequentLoading && _hasLoadedFrequent && _allFrequent.Count == 0 && !HasFilter && !IsFullCatalogMode && Items.Count == 0)
        {
            _ = QueryFullCatalogCoreAsync(1);
        }
    }

    public void BeginCustomerFrequentLoad()
    {
        CancelPending();
        _manualFullCatalog = false;
        _isFrequentLoading = true;
        _hasLoadedFrequent = false;
        _allFrequent.Clear();
        _frequentById.Clear();
        SetFiltersSilently("", "", "");
        ErrorMessage = string.Empty;
        IsFullCatalogMode = false;
        CurrentPage = 1;
        TotalCount = 0;
        Items.Clear();
        IsLoading = true;
        NotifyMeta();
    }

    public void CompleteCustomerFrequentLoad(IReadOnlyList<OutboundCustomerMaterialItem> items, bool succeeded = true)
    {
        _isFrequentLoading = false;
        _hasLoadedFrequent = succeeded;
        _allFrequent = items.ToList();
        _frequentById = _allFrequent
            .Where(x => !string.IsNullOrWhiteSpace(x.MaterialId))
            .GroupBy(x => x.MaterialId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        if (!HasFilter && !_manualFullCatalog)
        {
            if (_allFrequent.Count > 0)
            {
                IsFullCatalogMode = false;
                ErrorMessage = string.Empty;
                IsLoading = false;
                RenderFrequent();
                NotifyMeta();
                return;
            }

            if (_isStepActive && Items.Count == 0)
            {
                _ = QueryFullCatalogCoreAsync(1);
                return;
            }
        }

        IsLoading = false;
        NotifyMeta();
    }

    public void ClearForNoCustomer()
    {
        CancelPending();
        _manualFullCatalog = false;
        _isFrequentLoading = false;
        _hasLoadedFrequent = false;
        _allFrequent.Clear();
        _frequentById.Clear();
        SetFiltersSilently("", "", "");
        ErrorMessage = string.Empty;
        IsLoading = false;
        IsFullCatalogMode = false;
        CurrentPage = 1;
        TotalCount = 0;
        Items.Clear();
        NotifyMeta();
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
        if (!HasFilter) _manualFullCatalog = true;
        await QueryFullCatalogCoreAsync(1);
    }

    [RelayCommand]
    private async Task ResetFiltersAsync()
    {
        if (!CanInteract) return;
        CancelPending();
        SetFiltersSilently("", "", "");
        ErrorMessage = string.Empty;
        if (!_manualFullCatalog && _allFrequent.Count > 0)
        {
            IsLoading = false;
            IsFullCatalogMode = false;
            RenderFrequent();
            NotifyMeta();
            return;
        }
        await QueryFullCatalogCoreAsync(1);
    }

    [RelayCommand]
    private void SwitchToFrequent()
    {
        if (!CanInteract) return;
        CancelPending();
        _manualFullCatalog = false;
        SetFiltersSilently("", "", "");
        ErrorMessage = string.Empty;
        IsLoading = false;
        IsFullCatalogMode = false;
        RenderFrequent();
        NotifyMeta();
    }

    [RelayCommand]
    private async Task SwitchToFullCatalogAsync()
    {
        if (!CanInteract) return;
        CancelDebounce();
        _manualFullCatalog = true;
        await QueryFullCatalogCoreAsync(1);
    }

    [RelayCommand]
    private Task PreviousPageAsync() => CanGoPrevious ? QueryFullCatalogCoreAsync(CurrentPage - 1) : Task.CompletedTask;

    [RelayCommand]
    private Task NextPageAsync() => CanGoNext ? QueryFullCatalogCoreAsync(CurrentPage + 1) : Task.CompletedTask;

    [RelayCommand]
    private void ToggleItem(FrequentMaterialOptionVm? option)
    {
        if (option is not null && CanInteract) _onToggleItem(option);
    }

    private void HandleFilterChanged()
    {
        OnPropertyChanged(nameof(HasFilter));
        NotifyMeta();
        if (_suppressAutoSearch || _disposed) return;

        CancelDebounce();
        if (!HasFilter && !_manualFullCatalog && _allFrequent.Count > 0)
        {
            CancelQuery();
            IsLoading = false;
            IsFullCatalogMode = false;
            RenderFrequent();
            NotifyMeta();
            return;
        }

        _ = DebounceSearchAsync();
    }

    private async Task DebounceSearchAsync()
    {
        var cts = new CancellationTokenSource();
        _debounceCts = cts;
        try
        {
            await Task.Delay(DefaultDebounceMs, cts.Token);
            if (!cts.Token.IsCancellationRequested && !_disposed)
            {
                await QueryFullCatalogCoreAsync(1);
            }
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
        NotifyMeta();

        var m = FilterModel?.Trim();
        var n = FilterName?.Trim();
        var s = FilterSpecification?.Trim();
        var hasFilter = !string.IsNullOrEmpty(m) || !string.IsNullOrEmpty(n) || !string.IsNullOrEmpty(s);

        try
        {
            var pageData = await _apiClient.GetMaterialsAsync(CurrentPage, DefaultPageSize, new MaterialQueryFilters
            {
                Model = string.IsNullOrEmpty(m) ? null : m,
                Name = string.IsNullOrEmpty(n) ? null : n,
                Specification = string.IsNullOrEmpty(s) ? null : s
            }, ct);
            if (ct.IsCancellationRequested || _disposed) return;

            var apiItems = pageData.List ?? [];
            var rows = new List<FrequentMaterialOptionVm>(apiItems.Count + 4);
            var added = new HashSet<string>(StringComparer.Ordinal);

            if (CurrentPage == 1 && hasFilter && _allFrequent.Count > 0)
            {
                var apiById = apiItems.Where(x => !string.IsNullOrWhiteSpace(x.Id)).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First());
                foreach (var freq in _allFrequent)
                {
                    if (!Matches(freq, m, n, s) || string.IsNullOrWhiteSpace(freq.MaterialId) || !added.Add(freq.MaterialId)) continue;
                    rows.Add(apiById.TryGetValue(freq.MaterialId, out var full)
                        ? new FrequentMaterialOptionVm(full, _isMaterialPicked(full.Id), freq.DeliveryCount)
                        : new FrequentMaterialOptionVm(freq, _isMaterialPicked(freq.MaterialId)));
                }
            }

            foreach (var mat in apiItems)
            {
                if (string.IsNullOrWhiteSpace(mat.Id) || !added.Add(mat.Id)) continue;
                var cnt = _frequentById.TryGetValue(mat.Id, out var freq) ? freq.DeliveryCount : 0;
                rows.Add(new FrequentMaterialOptionVm(mat, _isMaterialPicked(mat.Id), cnt));
            }

            Items.Clear();
            foreach (var row in rows) Items.Add(row);
            TotalCount = pageData.Total;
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
                NotifyMeta();
            }
        }
    }

    private void RenderFrequent()
    {
        Items.Clear();
        foreach (var item in _allFrequent)
        {
            Items.Add(new FrequentMaterialOptionVm(item, _isMaterialPicked(item.MaterialId)));
        }
    }

    private static bool Matches(OutboundCustomerMaterialItem item, string? m, string? n, string? s)
    {
        if (!string.IsNullOrEmpty(m) && !item.Model.Contains(m, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(n) && !item.Name.Contains(n, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(s) && !item.Specification.Contains(s, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private void SetFiltersSilently(string m, string n, string s)
    {
        _suppressAutoSearch = true;
        try { FilterModel = m; FilterName = n; FilterSpecification = s; }
        finally { _suppressAutoSearch = false; }
        OnPropertyChanged(nameof(HasFilter));
    }

    private void NotifyMeta()
    {
        OnPropertyChanged(nameof(FrequentCount));
        OnPropertyChanged(nameof(FrequentTabText));
        OnPropertyChanged(nameof(TotalPages));
        OnPropertyChanged(nameof(ShowPaginationBar));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(PageSummary));
        OnPropertyChanged(nameof(ScopeHint));
    }

    private void CancelDebounce() { _debounceCts?.Cancel(); _debounceCts?.Dispose(); _debounceCts = null; }
    private void CancelQuery() { _queryCts?.Cancel(); _queryCts?.Dispose(); _queryCts = null; }
    private void CancelPending() { CancelDebounce(); CancelQuery(); }

    public void Dispose()
    {
        _disposed = true;
        CancelPending();
    }
}
