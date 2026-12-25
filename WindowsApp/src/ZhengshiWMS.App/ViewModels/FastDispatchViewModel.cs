using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.ViewModels;

public sealed partial class FrequentMaterialOptionVm : ObservableObject
{
    public OutboundCustomerMaterialItem Item { get; }

    [ObservableProperty] private bool _isPicked;

    public string MaterialId => Item.MaterialId;
    public string Name => Item.Name;
    public string Model => Item.Model;
    public string Specification => Item.Specification;
    public string Unit => Item.Unit;
    public long DeliveryCount => Item.DeliveryCount;
    public string SubLine => string.IsNullOrWhiteSpace(Specification)
        ? $"{Name} · 历史发货 {DeliveryCount} 次"
        : $"{Name} · {Specification} · 历史 {DeliveryCount} 次";
    public string ActionText => IsPicked ? "✓ 已选" : "+ 选上";

    partial void OnIsPickedChanged(bool value) => OnPropertyChanged(nameof(ActionText));

    public FrequentMaterialOptionVm(OutboundCustomerMaterialItem item, bool isPicked)
    {
        Item = item;
        _isPicked = isPicked;
    }
}

public sealed partial class DispatchLineItem : ObservableObject
{
    private bool _syncingQuantity;

    public string MaterialId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string Specification { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;

    [ObservableProperty] private int _index;
    [ObservableProperty] private decimal? _quantity;
    [ObservableProperty] private string _quantityText = string.Empty;

    public string PrimaryDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SecondaryDisplay => string.IsNullOrWhiteSpace(Specification)
        ? Name
        : $"{Name} · {Specification}";

    partial void OnQuantityChanged(decimal? value)
    {
        if (_syncingQuantity) return;
        _syncingQuantity = true;
        try
        {
            QuantityText = value.HasValue
                ? value.Value.ToString("0.###", CultureInfo.InvariantCulture)
                : string.Empty;
        }
        finally
        {
            _syncingQuantity = false;
        }
    }

    partial void OnQuantityTextChanged(string value)
    {
        if (_syncingQuantity) return;
        _syncingQuantity = true;
        try
        {
            var trimmed = value?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                Quantity = null;
            }
            else if (decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) && parsed > 0m)
            {
                Quantity = Math.Round(parsed, 3, MidpointRounding.AwayFromZero);
            }
            else
            {
                Quantity = null;
            }
        }
        finally
        {
            _syncingQuantity = false;
        }
    }
}

public sealed partial class FastDispatchViewModel : ObservableObject, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly UserSession _session;
    private readonly IDialogService _dialogs;
    private readonly Action<string> _onSaved;
    private readonly Action _onCancelled;
    private readonly Action<string, bool> _onNotify;

    private List<CustomerItem> _allCustomers = [];
    private List<OperatingEntityOption> _allOperatingEntities = [];
    private List<OutboundCustomerMaterialItem> _allFrequentMaterials = [];
    private CancellationTokenSource? _frequentCts;
    private CancellationTokenSource? _recentCustomersCts;
    private OutboundOrderItem? _editingOrder;
    private bool _customersLoaded;
    private bool _entitiesLoaded;
    private bool _suppressDirty;

    public ObservableCollection<CustomerItem> FilteredCustomers { get; } = [];
    public ObservableCollection<RecentCustomerOptionVm> RecentCustomers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityOptions { get; } = [];
    public ObservableCollection<FrequentMaterialOptionVm> FrequentMaterials { get; } = [];
    public ObservableCollection<OutboundOrderItem> HistoryOrders { get; } = [];
    public ObservableCollection<DispatchLineItem> Lines { get; } = [];

    public IReadOnlyList<string> OrderTypes { get; } = OutboundTypes.All;

    [ObservableProperty] private int _currentStep; // 0: 选客户, 1: 选货物, 2: 核对数量并打印
    [ObservableProperty] private string _customerSearchText = string.Empty;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _orderType = OutboundTypes.Sale;
    [ObservableProperty] private string _orderCode = string.Empty;
    [ObservableProperty] private DateTime _departureDate = BeijingTime.Today;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private string _frequentKeyword = string.Empty;
    [ObservableProperty] private OutboundOrderItem? _selectedHistoryOrder;

    [ObservableProperty] private bool _isEditMode;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isLoadingFrequent;
    [ObservableProperty] private bool _isLoadingRecentCustomers;
    [ObservableProperty] private bool _recentCustomersLoadFailed;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private string _statusMessage = "请先选好客户，按步骤轻松完成开单。";
    [ObservableProperty] private bool _hasError;

    public bool IsStep0 => CurrentStep == 0;
    public bool IsStep1 => CurrentStep == 1;
    public bool IsStep2 => CurrentStep == 2;
    public bool HasSelectedCustomer => SelectedCustomer is not null && !string.IsNullOrWhiteSpace(SelectedCustomer.Id);
    public string SelectedCustomerName => SelectedCustomer?.Name ?? "尚未选择客户";
    public bool HasHistoryOrders => HistoryOrders.Count > 0;
    public int LinesCount => Lines.Count;
    public string DepartureDateText => DepartureDate.ToString("yyyy-MM-dd");

    public bool IsSaleType => OrderType == OutboundTypes.Sale;
    public bool IsSampleType => OrderType == OutboundTypes.Sample;
    public bool IsGiftType => OrderType == OutboundTypes.Gift;

    public string PageTitle => IsEditMode && _editingOrder is not null
        ? $"修改未签收送货单 · {_editingOrder.Code}"
        : "极速开单";

    public string SaveOnlyButtonText => IsEditMode ? "仅保存修改" : "仅保存（不打印）";
    public string SaveAndPrintButtonText => IsEditMode ? "保存并打印送货单" : "开单并打印送货单";
    public string NextToStep2Text => Lines.Count > 0 ? $"下一步：填数量（已选 {Lines.Count} 种）→" : "请先选至少 1 种货物";

    public string SummaryText
    {
        get
        {
            var totalQty = Lines.Sum(x => x.Quantity ?? 0m);
            var units = Lines.Select(x => x.Unit).Where(u => !string.IsNullOrWhiteSpace(u)).Distinct().ToList();
            var qtyLabel = units.Count == 1
                ? $"{totalQty.ToString("0.###", CultureInfo.InvariantCulture)} {units[0]}"
                : totalQty.ToString("0.###", CultureInfo.InvariantCulture);
            return $"共 {Lines.Count} 种货物 · 合计 {qtyLabel}";
        }
    }

    public FastDispatchViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string> onSaved,
        Action onCancelled,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _session = session;
        _dialogs = dialogs;
        _onSaved = onSaved;
        _onCancelled = onCancelled;
        _onNotify = onNotify;

        Lines.CollectionChanged += (_, _) =>
        {
            RenumberLines();
            SyncFrequentPickedFlags();
            OnPropertyChanged(nameof(LinesCount));
            OnPropertyChanged(nameof(SummaryText));
            OnPropertyChanged(nameof(NextToStep2Text));
        };
        HistoryOrders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasHistoryOrders));
    }

    partial void OnCurrentStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStep0));
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
    }

    partial void OnIsEditModeChanged(bool value)
    {
        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(SaveOnlyButtonText));
        OnPropertyChanged(nameof(SaveAndPrintButtonText));
    }

    public async Task EnsureCustomersLoadedAsync()
    {
        _ = LoadRecentCustomersAsync();
        if (_customersLoaded) return;
        await (_customersLoadTask ??= ReloadCustomersInternalAsync());
    }

    private Task? _customersLoadTask;
    private bool _suppressCustomerSelectionSideEffects;

    private async Task ReloadCustomersInternalAsync()
    {
        try
        {
            await ReloadCustomersAsync();
        }
        finally
        {
            _customersLoadTask = null;
        }
    }

    public async Task ReloadCustomersAsync()
    {
        _ = LoadRecentCustomersAsync();
        try
        {
            var prevId = SelectedCustomer?.Id;
            var list = await _apiClient.GetCustomersAsync();
            _allCustomers = list.ToList();
            _customersLoaded = true;
            ApplyCustomerFilter(prevId);
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"加载客户列表失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    public async Task EnsureOperatingEntitiesLoadedAsync()
    {
        if (_entitiesLoaded) return;
        await ReloadOperatingEntitiesAsync();
    }

    public async Task ReloadOperatingEntitiesAsync()
    {
        try
        {
            var prevId = SelectedOperatingEntity?.Id;
            var list = await _apiClient.GetOperatingEntityOptionsAsync("active");
            _allOperatingEntities = list.ToList();
            _entitiesLoaded = true;
            RebuildOperatingEntityOptions(prevId);
        }
        catch
        {
            // 经营主体选项加载失败不阻塞主开单流程，服务端仍按客户默认主体自动兜底
        }
    }

    private void RebuildOperatingEntityOptions(string? preferredId, string? fallbackName = null)
    {
        var prevSuppress = _suppressDirty;
        _suppressDirty = true;
        try
        {
            OperatingEntityOptions.Clear();
            foreach (var item in _allOperatingEntities)
            {
                OperatingEntityOptions.Add(item);
            }
            if (!string.IsNullOrWhiteSpace(preferredId) &&
                !OperatingEntityOptions.Any(x => string.Equals(x.Id, preferredId, StringComparison.Ordinal)))
            {
                var label = string.IsNullOrWhiteSpace(fallbackName) ? "历史主体（已停用）" : fallbackName.Trim();
                OperatingEntityOptions.Add(new OperatingEntityOption
                {
                    Id = preferredId,
                    Name = label,
                    ShortName = label,
                    Status = "disabled"
                });
            }

            if (!string.IsNullOrWhiteSpace(preferredId))
            {
                SelectedOperatingEntity = OperatingEntityOptions.FirstOrDefault(x => string.Equals(x.Id, preferredId, StringComparison.Ordinal));
            }
            else if (OperatingEntityOptions.Count > 0)
            {
                SelectedOperatingEntity = OperatingEntityOptions.FirstOrDefault(x => x.IsDefault) ?? OperatingEntityOptions[0];
            }
            else
            {
                SelectedOperatingEntity = null;
            }
        }
        finally
        {
            _suppressDirty = prevSuppress;
        }
    }

    public void StartCreate()
    {
        _suppressDirty = true;
        _editingOrder = null;
        IsEditMode = false;
        CurrentStep = 0;
        OrderCode = string.Empty;
        OrderType = OutboundTypes.Sale;
        DepartureDate = BeijingTime.Today;
        Remark = string.Empty;
        CustomerSearchText = string.Empty;
        FrequentKeyword = string.Empty;
        Lines.Clear();
        HistoryOrders.Clear();
        FrequentMaterials.Clear();
        _allFrequentMaterials.Clear();
        SelectedCustomer = null;
        SelectedHistoryOrder = null;
        RebuildOperatingEntityOptions(null);
        HasError = false;
        StatusMessage = "第一步：先选好要发货的客户。";
        IsDirty = false;
        _suppressDirty = false;
        _ = EnsureCustomersLoadedAsync();
        _ = EnsureOperatingEntitiesLoadedAsync();
    }

    public async Task StartEditAsync(OutboundOrderItem order)
    {
        _suppressDirty = true;
        _editingOrder = order;
        IsEditMode = true;
        CurrentStep = 0;
        OrderCode = order.Code;
        OrderType = OutboundTypes.IsValid(order.Type) ? order.Type : OutboundTypes.Sale;
        DepartureDate = order.DepartureTime > 0 ? BeijingTime.FromUnix(order.DepartureTime).Date : BeijingTime.Today;
        Remark = order.Remark ?? string.Empty;
        Lines.Clear();
        HasError = false;
        StatusMessage = $"正在读取送货单 {order.Code}……";

        IsBusy = true;
        try
        {
            await EnsureCustomersLoadedAsync();
            await EnsureOperatingEntitiesLoadedAsync();
            ApplyCustomerFilter(order.CustomerId);
            RebuildOperatingEntityOptions(order.OperatingEntityId, !string.IsNullOrWhiteSpace(order.OperatingEntityName) ? order.OperatingEntityName : order.OperatingEntityShortName);
            var mats = await _apiClient.GetOutboundMaterialsAsync(order.Code);
            foreach (var m in mats)
            {
                AddOrUpdateLine(m.MaterialId, m.Name, m.Model, m.Specification, m.Unit, m.Quantity > 0m ? m.Quantity : null, incrementIfExists: false);
            }
            // 修改单据时直接进入第 3 步“核对数量”，少点两次
            CurrentStep = Lines.Count > 0 ? 2 : 1;
            StatusMessage = $"已打开 {order.Code}，可直接调整数量后保存。";
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"读取送货单失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
            IsDirty = false;
            _suppressDirty = false;
        }
    }

    partial void OnCustomerSearchTextChanged(string value) => ApplyCustomerFilter(SelectedCustomer?.Id);
    partial void OnFrequentKeywordChanged(string value) => ApplyFrequentFilter();

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        if (_suppressCustomerSelectionSideEffects)
        {
            OnPropertyChanged(nameof(HasSelectedCustomer));
            OnPropertyChanged(nameof(SelectedCustomerName));
            SyncRecentCustomerSelection();
            return;
        }
        if (!_suppressDirty && value is not null && !string.IsNullOrWhiteSpace(value.OperatingEntityId))
        {
            RebuildOperatingEntityOptions(
                value.OperatingEntityId,
                !string.IsNullOrWhiteSpace(value.OperatingEntityName) ? value.OperatingEntityName : value.OperatingEntityShortName);
        }
        OnPropertyChanged(nameof(HasSelectedCustomer));
        OnPropertyChanged(nameof(SelectedCustomerName));
        SyncRecentCustomerSelection();
        if (HasSelectedCustomer) HasError = false;
        MarkDirty();
        _ = LoadCustomerContextAsync(value?.Id);
    }

    [RelayCommand]
    private Task RefreshRecentCustomersAsync() => LoadRecentCustomersAsync();

    public async Task LoadRecentCustomersAsync()
    {
        _recentCustomersCts?.Cancel();
        _recentCustomersCts?.Dispose();
        _recentCustomersCts = new CancellationTokenSource();
        var ct = _recentCustomersCts.Token;

        IsLoadingRecentCustomers = true;
        RecentCustomersLoadFailed = false;
        try
        {
            var items = await _apiClient.GetRecentCustomersAsync(days: 5, limit: 5, ct);
            if (ct.IsCancellationRequested) return;
            var selectedId = SelectedCustomer?.Id;
            RecentCustomers.Clear();
            for (var i = 0; i < items.Count && i < 5; i++)
            {
                var item = items[i];
                var isSelected = !string.IsNullOrWhiteSpace(selectedId)
                    && string.Equals(item.CustomerId, selectedId, StringComparison.Ordinal);
                RecentCustomers.Add(new RecentCustomerOptionVm(item, i + 1, isSelected));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!ct.IsCancellationRequested)
            {
                RecentCustomers.Clear();
                RecentCustomersLoadFailed = true;
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsLoadingRecentCustomers = false;
        }
    }

    private void SyncRecentCustomerSelection()
    {
        var selectedId = SelectedCustomer?.Id;
        foreach (var item in RecentCustomers)
        {
            item.IsSelected = !string.IsNullOrWhiteSpace(selectedId)
                && string.Equals(item.CustomerId, selectedId, StringComparison.Ordinal);
        }
    }

    [RelayCommand]
    private void SelectRecentCustomer(RecentCustomerOptionVm? option)
    {
        if (option is null || IsBusy) return;
        var targetId = option.CustomerId;
        if (string.IsNullOrWhiteSpace(targetId)) return;

        var match = _allCustomers.FirstOrDefault(c => string.Equals(c.Id, targetId, StringComparison.Ordinal));
        if (match is null)
        {
            match = new CustomerItem
            {
                Id = option.Item.CustomerId,
                Name = option.Item.CustomerName,
                Code = option.Item.CustomerCode,
                DefaultTaxMode = option.Item.DefaultTaxMode,
                OperatingEntityId = option.Item.OperatingEntityId,
                OperatingEntityName = option.Item.OperatingEntityName,
                OperatingEntityShortName = option.Item.OperatingEntityShortName,
            };
            _allCustomers.Insert(0, match);
        }

        if (!FilteredCustomers.Any(c => string.Equals(c.Id, targetId, StringComparison.Ordinal)))
        {
            if (!string.IsNullOrEmpty(CustomerSearchText))
            {
                CustomerSearchText = string.Empty;
            }
            if (!FilteredCustomers.Any(c => string.Equals(c.Id, targetId, StringComparison.Ordinal)))
            {
                FilteredCustomers.Insert(0, match);
            }
        }

        SelectedCustomer = FilteredCustomers.FirstOrDefault(c => string.Equals(c.Id, targetId, StringComparison.Ordinal)) ?? match;
    }

    partial void OnSelectedOperatingEntityChanged(OperatingEntityOption? value) => MarkDirty();

    partial void OnOrderTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsSaleType));
        OnPropertyChanged(nameof(IsSampleType));
        OnPropertyChanged(nameof(IsGiftType));
        MarkDirty();
    }

    partial void OnOrderCodeChanged(string value) => MarkDirty();

    partial void OnDepartureDateChanged(DateTime value)
    {
        OnPropertyChanged(nameof(DepartureDateText));
        MarkDirty();
    }

    partial void OnRemarkChanged(string value) => MarkDirty();

    [RelayCommand]
    private void SelectOrderType(string type)
    {
        if (OutboundTypes.IsValid(type)) OrderType = type;
    }

    private void ShowValidationAlert(string title, string message)
    {
        HasError = true;
        StatusMessage = message;
        _dialogs.ShowWarning(title, message);
    }

    [RelayCommand]
    private void GoToStep(string stepText)
    {
        if (!int.TryParse(stepText, out var target)) return;
        if (target == 1 && !HasSelectedCustomer)
        {
            ShowValidationAlert("请先选择客户", "请先在上方挑选要发货的客户，再进入下一步选货物。");
            return;
        }
        if (target == 2)
        {
            if (!HasSelectedCustomer)
            {
                CurrentStep = 0;
                ShowValidationAlert("请先选择客户", "请先选好发货客户。");
                return;
            }
            if (Lines.Count == 0)
            {
                CurrentStep = 1;
                ShowValidationAlert("请先选择货物", "请先选好至少一种要发的货物，再进入下一步核对数量。");
                return;
            }
        }
        HasError = false;
        CurrentStep = Math.Clamp(target, 0, 2);
        StatusMessage = CurrentStep switch
        {
            0 => "第一步：确认发货客户和出库类型。",
            1 => "第二步：点选客户常拿的货，或点「去全库找货」挑选。",
            _ => "第三步：点“− / +”或直接打字核对数量，无误后点右下角按钮即可。"
        };
    }

    [RelayCommand]
    private void NextFromStep0() => GoToStep("1");

    [RelayCommand]
    private void NextFromStep1() => GoToStep("2");

    private void ApplyCustomerFilter(string? preserveId)
    {
        var kw = CustomerSearchText?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(kw)
            ? _allCustomers
            : _allCustomers.Where(c =>
                c.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || c.Code.Contains(kw, StringComparison.OrdinalIgnoreCase)).ToList();

        var currentSelectedId = SelectedCustomer?.Id;
        var isSameCustomer = !string.IsNullOrWhiteSpace(preserveId)
            && string.Equals(preserveId, currentSelectedId, StringComparison.Ordinal);
        _suppressCustomerSelectionSideEffects = isSameCustomer;
        try
        {
            FilteredCustomers.Clear();
            foreach (var c in filtered) FilteredCustomers.Add(c);

            if (!string.IsNullOrWhiteSpace(preserveId))
            {
                var match = FilteredCustomers.FirstOrDefault(c => c.Id == preserveId);
                if (match is not null) SelectedCustomer = match;
            }
        }
        finally
        {
            _suppressCustomerSelectionSideEffects = false;
        }
    }

    private async Task LoadCustomerContextAsync(string? customerId)
    {
        _frequentCts?.Cancel();
        _frequentCts?.Dispose();
        _frequentCts = null;
        FrequentMaterials.Clear();
        _allFrequentMaterials.Clear();
        HistoryOrders.Clear();
        SelectedHistoryOrder = null;

        if (string.IsNullOrWhiteSpace(customerId)) return;

        _frequentCts = new CancellationTokenSource();
        var ct = _frequentCts.Token;
        IsLoadingFrequent = true;

        try
        {
            var freqTask = _apiClient.GetCustomerMaterialsAsync(customerId, null, 80, ct);
            var histTask = _apiClient.GetOutboundOrdersAsync(new OutboundOrdersQuery
            {
                Page = 1,
                Size = 10,
                CustomerId = customerId
            }, ct);

            await Task.WhenAll(freqTask, histTask);
            if (ct.IsCancellationRequested) return;

            _allFrequentMaterials = freqTask.Result.ToList();
            ApplyFrequentFilter();

            foreach (var h in histTask.Result.List)
            {
                if (_editingOrder is not null && string.Equals(h.Code, _editingOrder.Code, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                HistoryOrders.Add(h);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _onNotify($"加载客户常购物料失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsLoadingFrequent = false;
        }
    }

    private void ApplyFrequentFilter()
    {
        var kw = FrequentKeyword?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(kw)
            ? _allFrequentMaterials
            : _allFrequentMaterials.Where(m =>
                m.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || m.Model.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || m.Specification.Contains(kw, StringComparison.OrdinalIgnoreCase)).ToList();

        var pickedIds = Lines.Select(x => x.MaterialId).ToHashSet(StringComparer.Ordinal);
        FrequentMaterials.Clear();
        foreach (var item in filtered)
        {
            FrequentMaterials.Add(new FrequentMaterialOptionVm(item, pickedIds.Contains(item.MaterialId)));
        }
    }

    private void SyncFrequentPickedFlags()
    {
        var pickedIds = Lines.Select(x => x.MaterialId).ToHashSet(StringComparer.Ordinal);
        foreach (var opt in FrequentMaterials)
        {
            opt.IsPicked = pickedIds.Contains(opt.MaterialId);
        }
    }

    [RelayCommand]
    private void ToggleFrequentMaterial(FrequentMaterialOptionVm? option)
    {
        if (option is null || IsBusy) return;
        var existing = Lines.FirstOrDefault(x => x.MaterialId == option.MaterialId);
        if (existing is not null)
        {
            Lines.Remove(existing);
            MarkDirty();
            StatusMessage = $"已取消选择「{option.Name}」。";
        }
        else
        {
            AddOrUpdateLine(option.MaterialId, option.Name, option.Model, option.Specification, option.Unit, null, incrementIfExists: false);
            HasError = false;
            StatusMessage = $"已选上「{option.Name}（{option.Model}）」。";
        }
    }

    [RelayCommand]
    private void AddFrequentMaterial(OutboundCustomerMaterialItem? item)
    {
        if (item is null || IsBusy) return;
        AddOrUpdateLine(item.MaterialId, item.Name, item.Model, item.Specification, item.Unit, null, incrementIfExists: true);
    }

    [RelayCommand]
    private void PickMaterials()
    {
        if (IsBusy) return;
        var existing = Lines.Select(x => x.MaterialId).ToHashSet(StringComparer.Ordinal);
        var picked = _dialogs.PickMaterials(existing);
        if (picked is null || picked.Count == 0) return;

        foreach (var m in picked)
        {
            AddOrUpdateLine(m.Id, m.Name, m.Model, m.Specification, m.Unit, null, incrementIfExists: false);
        }
        HasError = false;
        StatusMessage = $"已新选 {picked.Count} 种货物。";
    }

    [RelayCommand]
    private async Task CopyHistoryOrderAsync()
    {
        if (SelectedHistoryOrder is null || IsBusy) return;
        var code = SelectedHistoryOrder.Code;
        IsBusy = true;
        try
        {
            var mats = await _apiClient.GetOutboundMaterialsAsync(code);
            var added = 0;
            foreach (var m in mats)
            {
                if (Lines.Any(x => x.MaterialId == m.MaterialId)) continue;
                AddOrUpdateLine(m.MaterialId, m.Name, m.Model, m.Specification, m.Unit, m.Quantity > 0m ? m.Quantity : null, incrementIfExists: false);
                added++;
            }
            HasError = false;
            StatusMessage = added > 0
                ? $"已从上次单据 {code} 复制了 {added} 种货物。"
                : $"单据 {code} 里的货物都已经选过了。";
            SelectedHistoryOrder = null;
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"复制历史单据失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void IncrementQuantity(DispatchLineItem? line)
    {
        if (line is null || IsBusy) return;
        line.Quantity = line.Quantity is > 0m ? Math.Round(line.Quantity.Value + 1m, 3) : 1m;
    }

    [RelayCommand]
    private void DecrementQuantity(DispatchLineItem? line)
    {
        if (line is null || IsBusy) return;
        if (line.Quantity is > 1m)
        {
            line.Quantity = Math.Round(line.Quantity.Value - 1m, 3);
        }
    }

    [RelayCommand]
    private void RemoveLine(DispatchLineItem? line)
    {
        if (line is null || IsBusy) return;
        Lines.Remove(line);
        MarkDirty();
    }

    [RelayCommand]
    private void ClearLines()
    {
        if (Lines.Count == 0 || IsBusy) return;
        if (!_dialogs.Confirm("清空已选货物", "确定要清空当前已选的所有货物吗？", warning: true)) return;
        Lines.Clear();
        MarkDirty();
    }

    [RelayCommand]
    private void Cancel()
    {
        if (IsBusy) return;
        if (IsDirty && !_dialogs.Confirm("放弃当前内容", "当前送货单还没有保存，确定放弃并返回列表吗？", warning: true))
        {
            return;
        }
        StartCreate();
        _onCancelled();
    }

    [RelayCommand]
    private Task SaveOnlyAsync() => SubmitCoreAsync(andPrint: false);

    [RelayCommand]
    private Task SaveAndPrintAsync() => SubmitCoreAsync(andPrint: true);

    private async Task SubmitCoreAsync(bool andPrint)
    {
        if (IsBusy) return;
        if (!HasSelectedCustomer)
        {
            CurrentStep = 0;
            ShowValidationAlert("请先选择客户", "还没有选择发货客户，请先选好客户后再保存。");
            return;
        }
        if (!OutboundTypes.IsValid(OrderType))
        {
            CurrentStep = 0;
            ShowValidationAlert("请选择出库类型", "请在第一步选择销售出库、样品出库或赠品出库。");
            return;
        }
        if (DepartureDate.Date > BeijingTime.Today)
        {
            CurrentStep = 0;
            ShowValidationAlert("出库日期不正确", "出库日期不能晚于今天，请在「更多设置」里改成今天或之前的日期。");
            return;
        }
        var depDateText = BeijingTime.FormatDate(DepartureDate);
        if (Lines.Count == 0)
        {
            CurrentStep = 1;
            ShowValidationAlert("还没有选择货物", "请至少挑选一种要发的货物，再点击保存。");
            return;
        }
        for (var i = 0; i < Lines.Count; i++)
        {
            if (Lines[i].Quantity is not > 0m)
            {
                CurrentStep = 2;
                var msg = string.IsNullOrWhiteSpace(Lines[i].QuantityText)
                    ? $"请填写第 {i + 1} 行「{Lines[i].PrimaryDisplay}（{Lines[i].Name}）」的发货数量。"
                    : $"第 {i + 1} 行「{Lines[i].PrimaryDisplay}（{Lines[i].Name}）」的发货数量必须大于 0，请核对后重新填写。";
                ShowValidationAlert("发货数量不正确", msg);
                return;
            }
        }

        var matsPayload = Lines.Select(l => new OutboundDispatchMaterial
        {
            MaterialId = l.MaterialId,
            Quantity = l.Quantity!.Value
        }).ToList();

        IsBusy = true;
        HasError = false;
        StatusMessage = "正在保存送货单……";

        try
        {
            string savedCode;
            if (IsEditMode && _editingOrder is not null)
            {
                savedCode = _editingOrder.Code;
                await _apiClient.UpdateDispatchOutboundAsync(new OutboundDispatchUpdateRequest
                {
                    Code = _editingOrder.Code,
                    RevisionNo = _editingOrder.RevisionNo,
                    Type = OrderType,
                    CustomerId = SelectedCustomer!.Id,
                    OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                    DepartureTime = depDateText,
                    Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                    Materials = matsPayload
                });
            }
            else
            {
                var res = await _apiClient.DispatchOutboundAsync(new OutboundDispatchRequest
                {
                    Code = string.IsNullOrWhiteSpace(OrderCode) ? null : OrderCode.Trim(),
                    Type = OrderType,
                    CustomerId = SelectedCustomer!.Id,
                    OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
                    DepartureTime = depDateText,
                    Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                    Materials = matsPayload
                });
                savedCode = !string.IsNullOrWhiteSpace(res.Code) ? res.Code : OrderCode.Trim();
            }

            DeliveryPrintDocument? printDoc = null;
            if (andPrint && !string.IsNullOrWhiteSpace(savedCode))
            {
                StatusMessage = $"送货单 {savedCode} 已保存，正在准备打印预览……";
                try
                {
                    var order = await _apiClient.FindOutboundByCodeAsync(savedCode);
                    var orderMats = await _apiClient.GetOutboundMaterialsAsync(savedCode);
                    if (order is not null)
                    {
                        var companyName = DeliveryPrintTitleResolver.Resolve(order, _session.CompanyName);
                        if (string.IsNullOrWhiteSpace(companyName))
                        {
                            try { companyName = DeliveryPrintTitleResolver.Resolve(order, (await _apiClient.GetProfileAsync()).CompanyName); } catch { }
                        }
                        printDoc = new DeliveryPrintDocument(order, orderMats, companyName);
                    }
                }
                catch (Exception pEx)
                {
                    _dialogs.ShowWarning("打印数据读取失败", $"送货单 {savedCode} 已保存成功，但读取打印内容失败：{ApiErrorFormatter.Format(pEx)}。\r\n请在发货单列表中选中该单重新打印。");
                }
            }

            StartCreate();
            _onSaved(savedCode);

            if (andPrint && printDoc is not null)
            {
                _dialogs.ShowDeliveryPrintPreview(printDoc);
            }
        }
        catch (Exception ex)
        {
            HasError = true;
            var msg = ApiErrorFormatter.Format(ex);
            StatusMessage = $"保存失败：{msg}";
            _dialogs.ShowError("保存失败", ApiErrorFormatter.IsUncertainWriteError(ex)
                ? $"{msg}\r\n\r\n系统可能已经保存成功，请先回列表查看，切勿重复提交。"
                : msg);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void AddOrUpdateLine(string materialId, string name, string model, string spec, string unit, decimal? qty, bool incrementIfExists)
    {
        var existing = Lines.FirstOrDefault(x => x.MaterialId == materialId);
        if (existing is not null)
        {
            existing.Quantity = incrementIfExists
                ? Math.Round((existing.Quantity ?? 0m) + (qty is > 0m ? qty.Value : 1m), 3)
                : (qty is > 0m ? qty : null);
            OnPropertyChanged(nameof(SummaryText));
            MarkDirty();
            return;
        }

        var line = new DispatchLineItem
        {
            MaterialId = materialId,
            Name = name,
            Model = model,
            Specification = spec,
            Unit = unit,
            Quantity = qty is > 0m ? qty : null
        };
        line.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DispatchLineItem.Quantity))
            {
                OnPropertyChanged(nameof(SummaryText));
                MarkDirty();
            }
        };
        Lines.Add(line);
        MarkDirty();
    }

    private void RenumberLines()
    {
        for (var i = 0; i < Lines.Count; i++) Lines[i].Index = i + 1;
    }

    private void MarkDirty()
    {
        if (!_suppressDirty) IsDirty = true;
    }

    public void Dispose()
    {
        _frequentCts?.Cancel();
        _frequentCts?.Dispose();
        _recentCustomersCts?.Cancel();
        _recentCustomersCts?.Dispose();
    }
}
