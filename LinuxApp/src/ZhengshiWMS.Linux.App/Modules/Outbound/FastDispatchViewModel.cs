using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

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
    public string SecondaryDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";

    partial void OnQuantityChanged(decimal? value)
    {
        if (_syncingQuantity) return;
        _syncingQuantity = true;
        try
        {
            QuantityText = value.HasValue ? value.Value.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
        }
        finally { _syncingQuantity = false; }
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
            else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed) && parsed > 0m)
            {
                Quantity = Math.Round(parsed, 3, MidpointRounding.AwayFromZero);
            }
            else
            {
                Quantity = null;
            }
        }
        finally { _syncingQuantity = false; }
    }
}

public sealed partial class FastDispatchViewModel : ObservableObject, INavigationAware, INavigationGuard, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly UserSession _session;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action<string> _onSaved;
    private readonly Action _onCancelled;
    private readonly Action<string, bool> _onNotify;

    private List<CustomerItem> _allCustomers = [];
    private List<OperatingEntityOption> _allOperatingEntities = [];
    private OutboundOrderItem? _editingOrder;
    private CancellationTokenSource? _frequentCts;
    private bool _customersLoaded;
    private bool _entitiesLoaded;
    private bool _suppressDirty;

    public ObservableCollection<CustomerItem> FilteredCustomers { get; } = [];
    public ObservableCollection<RecentCustomerOptionVm> RecentCustomers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityOptions { get; } = [];
    public OutboundMaterialSearchViewModel MaterialSearch { get; }
    public ObservableCollection<OutboundOrderItem> HistoryOrders { get; } = [];
    public ObservableCollection<DispatchLineItem> Lines { get; } = [];

    [ObservableProperty] private int _currentStep; // 0 选客户 -> 1 选货物 -> 2 填数量与打印
    [ObservableProperty] private string _customerSearchText = string.Empty;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _orderType = OutboundTypes.Sale;
    [ObservableProperty] private string _orderCode = string.Empty;
    [ObservableProperty] private string _departureDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private OutboundOrderItem? _selectedHistoryOrder;

    [ObservableProperty] private bool _isEditMode;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private string _statusMessage = "第一步：选择发货客户（可一键点选近 5 天高频客户），随后挑货并直打 A5R 送货单。";
    [ObservableProperty] private bool _hasError;

    public bool IsStep0 => CurrentStep == 0;
    public bool IsStep1 => CurrentStep == 1;
    public bool IsStep2 => CurrentStep == 2;
    public bool HasSelectedCustomer => SelectedCustomer is not null && !string.IsNullOrWhiteSpace(SelectedCustomer.Id);
    public string SelectedCustomerName => SelectedCustomer?.Name ?? "尚未选择客户";
    public bool HasRecentCustomers => RecentCustomers.Count > 0;
    public bool HasHistoryOrders => HistoryOrders.Count > 0;
    public bool IsSaleType => OrderType == OutboundTypes.Sale;
    public bool IsSampleType => OrderType == OutboundTypes.Sample;
    public bool IsGiftType => OrderType == OutboundTypes.Gift;
    public string PageTitle => IsEditMode && _editingOrder is not null ? $"修改未签收送货单 · {_editingOrder.Code}" : "极速开单（无价送货单）";
    public string NextToStep2Text => Lines.Count > 0 ? $"下一步：填数量（已选 {Lines.Count} 种）→" : "请先选至少 1 种货物";
    public string SaveOnlyButtonText => IsEditMode ? "仅保存修改" : "仅保存（不打印）";
    public string SaveAndPrintButtonText => IsEditMode ? "保存并打印 A5R" : "开单并打印 A5R";

    public string SummaryText
    {
        get
        {
            var totalQty = Lines.Sum(x => x.Quantity ?? 0m);
            return $"共 {Lines.Count} 种货物 · 合计数量 {totalQty:0.###}";
        }
    }

    public bool HasUnsavedChanges => IsDirty && !IsBusy;
    public string UnsavedChangesPrompt => "当前极速开单表单有未保存内容，确定离开并放弃吗？";

    public FastDispatchViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        ILinuxDialogService dialogs,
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

        MaterialSearch = new OutboundMaterialSearchViewModel(
            _apiClient,
            id => Lines.Any(x => x.MaterialId == id),
            ToggleMaterialOption);

        Lines.CollectionChanged += (_, _) =>
        {
            RenumberLines();
            MaterialSearch.SyncPickedFlags(Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal));
            OnPropertyChanged(nameof(SummaryText));
            OnPropertyChanged(nameof(NextToStep2Text));
        };
        RecentCustomers.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRecentCustomers));
        HistoryOrders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasHistoryOrders));
    }

    partial void OnCurrentStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStep0));
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        MaterialSearch.SetStepActive(value == 1);
    }

    partial void OnIsBusyChanged(bool value) => MaterialSearch.CanInteract = !value;

    partial void OnIsEditModeChanged(bool value)
    {
        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(SaveOnlyButtonText));
        OnPropertyChanged(nameof(SaveAndPrintButtonText));
    }

    partial void OnOrderTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsSaleType));
        OnPropertyChanged(nameof(IsSampleType));
        OnPropertyChanged(nameof(IsGiftType));
        MarkDirty();
    }

    partial void OnCustomerSearchTextChanged(string value) => ApplyCustomerFilter(SelectedCustomer?.Id);

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        OnPropertyChanged(nameof(HasSelectedCustomer));
        OnPropertyChanged(nameof(SelectedCustomerName));
        foreach (var rc in RecentCustomers)
        {
            rc.IsSelected = value is not null && string.Equals(rc.CustomerId, value.Id, StringComparison.Ordinal);
        }

        if (value is null || string.IsNullOrWhiteSpace(value.Id))
        {
            MaterialSearch.ClearForNoCustomer();
            HistoryOrders.Clear();
            return;
        }

        if (!IsEditMode && !string.IsNullOrWhiteSpace(value.OperatingEntityId))
        {
            SelectOperatingEntityById(value.OperatingEntityId, value.OperatingEntityName);
        }

        MarkDirty();
        _ = LoadCustomerFrequentAndHistoryAsync(value.Id);
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        await EnsureMasterDataLoadedAsync();
    }

    public void StartCreate()
    {
        _suppressDirty = true;
        _editingOrder = null;
        IsEditMode = false;
        CurrentStep = 0;
        OrderCode = string.Empty;
        OrderType = OutboundTypes.Sale;
        DepartureDateText = BeijingTime.FormatDate(BeijingTime.Today);
        Remark = string.Empty;
        CustomerSearchText = string.Empty;
        Lines.Clear();
        HistoryOrders.Clear();
        SelectedCustomer = null;
        MaterialSearch.ClearForNoCustomer();
        HasError = false;
        StatusMessage = "第一步：先选好要发货的客户。";
        IsDirty = false;
        _suppressDirty = false;
        _ = EnsureMasterDataLoadedAsync();
    }

    public async Task StartEditAsync(OutboundOrderItem order)
    {
        await EnsureMasterDataLoadedAsync();
        _suppressDirty = true;
        _editingOrder = order;
        IsEditMode = true;
        CurrentStep = 2;
        OrderCode = order.Code;
        OrderType = OutboundTypes.IsValid(order.Type) ? order.Type : OutboundTypes.Sale;
        DepartureDateText = order.DepartureTime > 0 ? BeijingTime.FormatDate(order.DepartureTime) : BeijingTime.FormatDate(BeijingTime.Today);
        Remark = order.Remark ?? string.Empty;
        SelectedCustomer = _allCustomers.FirstOrDefault(c => string.Equals(c.Id, order.CustomerId, StringComparison.Ordinal))
                           ?? new CustomerItem { Id = order.CustomerId, Name = order.CustomerName };
        SelectOperatingEntityById(order.OperatingEntityId, order.OperatingEntityName);
        Lines.Clear();
        IsBusy = true;
        try
        {
            var mats = await _apiClient.GetOutboundMaterialsAsync(order.Code);
            foreach (var m in mats)
            {
                AddLine(m.MaterialId, m.Name, m.Model, m.Specification, m.Unit, m.Quantity > 0m ? m.Quantity : null);
            }
            StatusMessage = $"已载入未签收单据 {order.Code}，可直接修改数量或增删货物。";
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"加载单据明细失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
            IsDirty = false;
            _suppressDirty = false;
        }
    }

    private async Task EnsureMasterDataLoadedAsync()
    {
        _ = LoadRecentCustomersAsync();
        if (!_customersLoaded)
        {
            try
            {
                var list = await _apiClient.GetCustomersAsync();
                _allCustomers = list.ToList();
                _customersLoaded = true;
                ApplyCustomerFilter(SelectedCustomer?.Id);
            }
            catch (Exception ex)
            {
                HasError = true;
                StatusMessage = $"加载客户失败：{ApiErrorFormatter.Format(ex)}";
            }
        }
        if (!_entitiesLoaded)
        {
            try
            {
                var list = await _apiClient.GetOperatingEntityOptionsAsync("active");
                _allOperatingEntities = list.ToList();
                _entitiesLoaded = true;
                OperatingEntityOptions.Clear();
                foreach (var e in _allOperatingEntities) OperatingEntityOptions.Add(e);
                SelectedOperatingEntity ??= OperatingEntityOptions.FirstOrDefault(x => x.IsDefault) ?? OperatingEntityOptions.FirstOrDefault();
            }
            catch { }
        }
    }

    private async Task LoadRecentCustomersAsync()
    {
        try
        {
            var recent = await _apiClient.GetRecentCustomersAsync(days: 5, limit: 6);
            RecentCustomers.Clear();
            foreach (var r in recent)
            {
                RecentCustomers.Add(new RecentCustomerOptionVm(r, SelectedCustomer is not null && SelectedCustomer.Id == r.CustomerId));
            }
        }
        catch { }
    }

    private async Task LoadCustomerFrequentAndHistoryAsync(string customerId)
    {
        _frequentCts?.Cancel();
        _frequentCts?.Dispose();
        _frequentCts = new CancellationTokenSource();
        var ct = _frequentCts.Token;

        MaterialSearch.BeginCustomerFrequentLoad();
        try
        {
            var mats = await _apiClient.GetCustomerMaterialsAsync(customerId, limit: 60, ct: ct);
            if (!ct.IsCancellationRequested)
            {
                MaterialSearch.CompleteCustomerFrequentLoad(mats, succeeded: true);
            }
        }
        catch
        {
            if (!ct.IsCancellationRequested) MaterialSearch.CompleteCustomerFrequentLoad([], succeeded: false);
        }

        try
        {
            var hist = await _apiClient.GetOutboundOrdersAsync(new OutboundOrdersQuery { Page = 1, Size = 8, CustomerId = customerId }, ct);
            if (!ct.IsCancellationRequested)
            {
                HistoryOrders.Clear();
                foreach (var h in hist.List ?? []) HistoryOrders.Add(h);
            }
        }
        catch { }
    }

    private void ApplyCustomerFilter(string? keepId)
    {
        var kw = (CustomerSearchText ?? string.Empty).Trim();
        FilteredCustomers.Clear();
        foreach (var c in _allCustomers)
        {
            if (string.IsNullOrEmpty(kw)
                || c.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || c.Code.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                FilteredCustomers.Add(c);
            }
        }
        if (!string.IsNullOrWhiteSpace(keepId))
        {
            var match = FilteredCustomers.FirstOrDefault(x => x.Id == keepId);
            if (match is not null) SelectedCustomer = match;
        }
    }

    private void SelectOperatingEntityById(string? id, string? fallbackName)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        var found = OperatingEntityOptions.FirstOrDefault(x => x.Id == id);
        if (found is null)
        {
            found = new OperatingEntityOption { Id = id, Name = fallbackName ?? "历史主体", ShortName = fallbackName ?? "历史主体", Status = "disabled" };
            OperatingEntityOptions.Add(found);
        }
        SelectedOperatingEntity = found;
    }

    private void ToggleMaterialOption(FrequentMaterialOptionVm opt)
    {
        var existing = Lines.FirstOrDefault(x => x.MaterialId == opt.MaterialId);
        if (existing is not null)
        {
            Lines.Remove(existing);
            MarkDirty();
            return;
        }
        // 新建明细行数量不默认填 1（严格对齐 Web & WindowsApp 业务红线）
        AddLine(opt.MaterialId, opt.Name, opt.Model, opt.Specification, opt.Unit, qty: null);
    }

    private void AddLine(string materialId, string name, string model, string spec, string unit, decimal? qty)
    {
        var line = new DispatchLineItem
        {
            MaterialId = materialId,
            Name = name,
            Model = model,
            Specification = spec,
            Unit = unit,
            Quantity = qty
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

    [RelayCommand]
    private void PickRecentCustomer(RecentCustomerOptionVm? item)
    {
        if (item is null) return;
        var found = _allCustomers.FirstOrDefault(c => c.Id == item.CustomerId)
                    ?? new CustomerItem { Id = item.CustomerId, Name = item.CustomerName };
        SelectedCustomer = found;
        CurrentStep = 1;
    }

    [RelayCommand]
    private void SelectOrderType(string? type)
    {
        if (!string.IsNullOrWhiteSpace(type) && OutboundTypes.IsValid(type)) OrderType = type;
    }

    [RelayCommand]
    private async Task CopyFromHistoryOrderAsync()
    {
        if (SelectedHistoryOrder is null || IsBusy) return;
        IsBusy = true;
        try
        {
            var mats = await _apiClient.GetOutboundMaterialsAsync(SelectedHistoryOrder.Code);
            Lines.Clear();
            foreach (var m in mats)
            {
                AddLine(m.MaterialId, m.Name, m.Model, m.Specification, m.Unit, m.Quantity > 0m ? m.Quantity : null);
            }
            CurrentStep = 2;
            StatusMessage = $"已复制历史单据 {SelectedHistoryOrder.Code} 的 {Lines.Count} 项物料，请核对数量后保存。";
        }
        catch (Exception ex)
        {
            await _dialogs.ShowErrorAsync("复制历史单失败", ApiErrorFormatter.Format(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task GoStepAsync(string? stepText)
    {
        if (!int.TryParse(stepText, out var step)) return;
        if (step >= 1 && !HasSelectedCustomer)
        {
            await _dialogs.ShowWarningAsync("请先选择客户", "请先在第一步选择发货客户。");
            return;
        }
        if (step == 2 && Lines.Count == 0)
        {
            await _dialogs.ShowWarningAsync("还没有挑选货物", "请先在第二步挑选至少 1 种发货货物。");
            return;
        }
        CurrentStep = Math.Clamp(step, 0, 2);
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
        if (line.Quantity is > 1m) line.Quantity = Math.Round(line.Quantity.Value - 1m, 3);
    }

    [RelayCommand]
    private void RemoveLine(DispatchLineItem? line)
    {
        if (line is not null && !IsBusy) { Lines.Remove(line); MarkDirty(); }
    }

    [RelayCommand]
    private async Task CancelAsync()
    {
        if (IsBusy) return;
        if (IsDirty && !await _dialogs.ConfirmAsync("放弃当前开单内容", "送货单尚未保存，确定放弃并返回列表吗？", warning: true))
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
            await _dialogs.ShowWarningAsync("请先选择客户", "请选择发货客户后再保存。");
            return;
        }
        if (!BeijingTime.TryParseDate(DepartureDateText?.Trim(), out var depDate))
        {
            CurrentStep = 0;
            await _dialogs.ShowWarningAsync("出库日期格式不正确", "请按 YYYY-MM-DD 格式填写出库日期。");
            return;
        }
        if (depDate > DateOnly.FromDateTime(BeijingTime.Today))
        {
            CurrentStep = 0;
            await _dialogs.ShowWarningAsync("出库日期不能晚于今天", "请将出库日期调整为今天或之前。");
            return;
        }
        if (Lines.Count == 0)
        {
            CurrentStep = 1;
            await _dialogs.ShowWarningAsync("货物明细为空", "请至少选择一种货物。");
            return;
        }
        for (var i = 0; i < Lines.Count; i++)
        {
            if (Lines[i].Quantity is not > 0m)
            {
                CurrentStep = 2;
                await _dialogs.ShowWarningAsync("发货数量未填写或无效", $"请填写第 {i + 1} 行「{Lines[i].PrimaryDisplay}（{Lines[i].Name}）」的大于 0 的发货数量。");
                return;
            }
        }

        var depDateStr = depDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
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
                    DepartureTime = depDateStr,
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
                    DepartureTime = depDateStr,
                    Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                    Materials = matsPayload
                });
                savedCode = !string.IsNullOrWhiteSpace(res.Code) ? res.Code : OrderCode.Trim();
            }

            DeliveryPrintDocument? printDoc = null;
            if (andPrint && !string.IsNullOrWhiteSpace(savedCode))
            {
                StatusMessage = $"送货单 {savedCode} 已保存，正在准备 A5R 打印预览……";
                try
                {
                    var order = await _apiClient.FindOutboundByCodeAsync(savedCode);
                    var orderMats = await _apiClient.GetOutboundMaterialsAsync(savedCode);
                    if (order is not null)
                    {
                        printDoc = new DeliveryPrintDocument(order, orderMats, DeliveryPrintTitleResolver.Resolve(order, _session.CompanyName));
                    }
                }
                catch (Exception pEx)
                {
                    await _dialogs.ShowWarningAsync("读取打印数据失败", $"单据 {savedCode} 已保存，但读取打印明细失败：{ApiErrorFormatter.Format(pEx)}，请回到列表重打。");
                }
            }

            StartCreate();
            _onSaved(savedCode);
            if (andPrint && printDoc is not null)
            {
                await _dialogs.ShowDeliveryPrintPreviewAsync(printDoc);
            }
        }
        catch (Exception ex)
        {
            HasError = true;
            var msg = ApiErrorFormatter.Format(ex);
            StatusMessage = $"保存失败：{msg}";
            await _dialogs.ShowErrorAsync("保存送货单失败", ApiErrorFormatter.IsUncertainWriteError(ex)
                ? $"{msg}\n\n服务端可能已建单成功，请先回列表核对，切勿重复提交。"
                : msg);
        }
        finally
        {
            IsBusy = false;
        }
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
        MaterialSearch.Dispose();
        _frequentCts?.Cancel();
        _frequentCts?.Dispose();
    }
}
