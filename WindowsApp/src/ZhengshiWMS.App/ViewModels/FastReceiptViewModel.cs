using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.App.Modules.Common;
using ZhengshiWMS.App.Modules.Outbound;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.ViewModels;

public sealed record LocalAttachmentItem(string FullPath, string FileName);

public sealed partial class FastReceiptLineItem : ObservableObject
{
    private bool _syncingQuantity;
    private bool _syncingPrice;

    public string MaterialId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string Specification { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;
    public MaterialItem MaterialSnapshot { get; init; } = new();

    [ObservableProperty] private int _index;
    [ObservableProperty] private decimal? _quantity;
    [ObservableProperty] private string _quantityText = string.Empty;
    [ObservableProperty] private decimal _price;
    [ObservableProperty] private string _priceText = string.Empty;
    [ObservableProperty] private bool _isTaxIncluded = true;
    [ObservableProperty] private string _referenceHint = "暂无参考价";
    [ObservableProperty] private decimal? _referencePrice;

    public bool HasInvalidQuantity { get; private set; }
    public bool HasInvalidPrice { get; private set; }
    public string PrimaryDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SecondaryDisplay => string.IsNullOrWhiteSpace(Specification)
        ? Name
        : $"{Name} · {Specification}";
    public decimal Subtotal => Math.Round((Quantity ?? 0m) * Price, 3, MidpointRounding.AwayFromZero);
    public string TaxMode => IsTaxIncluded ? TaxModes.Included : TaxModes.Excluded;

    public void SetPrice(decimal newPrice)
    {
        var rounded = Math.Round(newPrice, 4, MidpointRounding.AwayFromZero);
        _syncingPrice = true;
        try
        {
            HasInvalidPrice = false;
            Price = rounded;
            PriceText = rounded.ToString("0.###", CultureInfo.InvariantCulture);
        }
        finally
        {
            _syncingPrice = false;
        }
        OnPropertyChanged(nameof(Subtotal));
    }

    partial void OnQuantityChanged(decimal? value)
    {
        if (!_syncingQuantity)
        {
            _syncingQuantity = true;
            try
            {
                HasInvalidQuantity = false;
                QuantityText = value.HasValue
                    ? value.Value.ToString("0.###", CultureInfo.InvariantCulture)
                    : string.Empty;
            }
            finally
            {
                _syncingQuantity = false;
            }
        }
        OnPropertyChanged(nameof(Subtotal));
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
                HasInvalidQuantity = false;
                Quantity = null;
            }
            else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed) && parsed > 0m)
            {
                HasInvalidQuantity = false;
                Quantity = Math.Round(parsed, 3, MidpointRounding.AwayFromZero);
            }
            else
            {
                HasInvalidQuantity = true;
                Quantity = null;
            }
        }
        finally
        {
            _syncingQuantity = false;
        }
    }

    partial void OnPriceChanged(decimal value)
    {
        if (!_syncingPrice)
        {
            _syncingPrice = true;
            try
            {
                HasInvalidPrice = false;
                PriceText = value.ToString("0.###", CultureInfo.InvariantCulture);
            }
            finally
            {
                _syncingPrice = false;
            }
        }
        OnPropertyChanged(nameof(Subtotal));
    }

    partial void OnPriceTextChanged(string value)
    {
        if (_syncingPrice) return;
        _syncingPrice = true;
        try
        {
            var trimmed = value?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(trimmed))
            {
                HasInvalidPrice = false;
                Price = 0m;
            }
            else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed))
            {
                HasInvalidPrice = false;
                Price = Math.Round(parsed, 4, MidpointRounding.AwayFromZero);
            }
            else
            {
                HasInvalidPrice = true;
            }
        }
        finally
        {
            _syncingPrice = false;
        }
    }
}

public sealed partial class FastReceiptViewModel : ObservableObject, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly OutboundWorkflowService _workflowService;
    private readonly IDialogService _dialogs;
    private readonly Action<string> _onSubmitted;
    private readonly Action<string, bool> _onNotify;
    private readonly bool _canEditCustomer;

    private List<CustomerItem> _allCustomers = [];
    private List<OperatingEntityOption> _allOperatingEntities = [];
    private CancellationTokenSource? _frequentCts;
    private CancellationTokenSource? _priceCts;
    private CancellationTokenSource? _recentCustomersCts;
    private bool _customersLoaded;
    private Task? _customersLoadTask;
    private bool _entitiesLoaded;
    private bool _suppressDirty;
    private bool _suppressCustomerSelectionSideEffects;
    private bool _syncingDates;

    public ObservableCollection<CustomerItem> FilteredCustomers { get; } = [];
    public ObservableCollection<RecentCustomerOptionVm> RecentCustomers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityOptions { get; } = [];
    public OutboundMaterialSearchViewModel MaterialSearch { get; }
    public ObservableCollection<FrequentMaterialOptionVm> FrequentMaterials => MaterialSearch.Items;
    public ObservableCollection<FastReceiptLineItem> Lines { get; } = [];
    public ObservableCollection<LocalAttachmentItem> Attachments { get; } = [];

    public IReadOnlyList<string> OrderTypes { get; } = OutboundTypes.All;

    [ObservableProperty] private int _currentStep; // 0: 填纸单抬头, 1: 选货物, 2: 填数量单价并签收
    [ObservableProperty] private string _orderCode = $"O-{BeijingTime.CurrentMonthPrefix()}-";
    [ObservableProperty] private string _orderType = OutboundTypes.Sale;
    [ObservableProperty] private string _customerSearchText = string.Empty;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _headerTaxMode = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;

    [ObservableProperty] private DateTime _unifiedDate = BeijingTime.Today;
    [ObservableProperty] private bool _useAdvancedDates;
    [ObservableProperty] private DateTime _pickingDate = BeijingTime.Today;
    [ObservableProperty] private DateTime? _packingDate;
    [ObservableProperty] private DateTime? _weighingDate;
    [ObservableProperty] private DateTime _departureDate = BeijingTime.Today;
    [ObservableProperty] private DateTime _receiptDate = BeijingTime.Today;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isLocked;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private bool _isLoadingFrequent;
    [ObservableProperty] private bool _isLoadingRecentCustomers;
    [ObservableProperty] private bool _recentCustomersLoadFailed;
    [ObservableProperty] private string _statusMessage = "第一步：先选客户并核对纸单单号与日期。";
    [ObservableProperty] private bool _hasError;

    public bool IsStep0 => CurrentStep == 0;
    public bool IsStep1 => CurrentStep == 1;
    public bool IsStep2 => CurrentStep == 2;
    public bool CanEditForm => !IsBusy && !IsLocked;
    public bool HasSelectedCustomer => SelectedCustomer is not null && !string.IsNullOrWhiteSpace(SelectedCustomer.Id);
    public string SelectedCustomerName => SelectedCustomer?.Name ?? "尚未选择客户";
    public string PartnerDefaultTaxMode => TaxModes.NormalizePartnerDefault(SelectedCustomer?.DefaultTaxMode);
    public string PartnerTaxBadgeText => $"档案：{TaxModes.PartnerLabel(PartnerDefaultTaxMode)}";
    public bool IsReceivableType => OutboundDomainHelper.IsReceivableType(OrderType);
    public bool ShowTaxSelector => HasSelectedCustomer && IsReceivableType;
    public bool NeedsExplicitTaxConfirm => HasSelectedCustomer && IsReceivableType && TaxModes.PartnerRequiresExplicitConfirm(PartnerDefaultTaxMode);
    public bool ShowTaxUnselectedBanner => NeedsExplicitTaxConfirm && !TaxModes.IsExplicitDocumentMode(HeaderTaxMode);
    public string TaxUnselectedBannerText => string.Equals(PartnerDefaultTaxMode, TaxModes.Unset, StringComparison.Ordinal)
        ? "该客户尚未设置默认计税方式，请明确选择本单「含税」或「未税」（提交时可一键补全档案）。"
        : "该客户为「混合（按单确认）」，请明确选择本单「含税」或「未税」。";
    public bool IsHeaderTaxIncluded
    {
        get => string.Equals(HeaderTaxMode, TaxModes.Included, StringComparison.Ordinal);
        set { if (value) HeaderTaxMode = TaxModes.Included; }
    }
    public bool IsHeaderTaxExcluded
    {
        get => string.Equals(HeaderTaxMode, TaxModes.Excluded, StringComparison.Ordinal);
        set { if (value) HeaderTaxMode = TaxModes.Excluded; }
    }
    public bool HeaderTaxIncluded
    {
        get => IsHeaderTaxIncluded;
        set => HeaderTaxMode = value ? TaxModes.Included : TaxModes.Excluded;
    }
    public string HeaderTaxLabel => !TaxModes.IsExplicitDocumentMode(HeaderTaxMode)
        ? "本单计税：待选择"
        : (IsHeaderTaxExcluded ? "本单未税（不开票）" : "本单含税（需开票）");
    public string UnifiedDateText => (UseAdvancedDates ? DepartureDate : UnifiedDate).ToString("yyyy-MM-dd");

    public bool IsSaleType => OrderType == OutboundTypes.Sale;
    public bool IsSampleType => OrderType == OutboundTypes.Sample;
    public bool IsGiftType => OrderType == OutboundTypes.Gift;

    public int LinesCount => Lines.Count;
    public decimal TotalQuantity => Lines.Sum(x => x.Quantity ?? 0m);
    public decimal TotalAmount => Lines.Sum(x => x.Subtotal);
    public decimal TaxableAmount => Lines.Where(x => x.IsTaxIncluded).Sum(x => x.Subtotal);
    public int UnpricedCount => Lines.Count(x => x.Price <= 0);

    public string FormattedTotalAmount => $"¥ {TotalAmount:0.00}";
    public string FormattedTaxableAmount => $"计入开票池：¥ {TaxableAmount:0.00}";
    public string UnpricedReminder => UnpricedCount > 0 ? $"还有 {UnpricedCount} 种未填单价" : "全部已填单价";
    public string NextToStep2Text => Lines.Count > 0 ? $"下一步：填数量和单价（已选 {Lines.Count} 种）→" : "请先选至少 1 种货物";

    public string SummaryBanner =>
        $"共 {Lines.Count} 种 · 总数量 {TotalQuantity:0.###} · 总金额 ¥{TotalAmount:0.00} · 开票池 ¥{TaxableAmount:0.00}";

    public FastReceiptViewModel(
        IWmsApiClient apiClient,
        OutboundWorkflowService workflowService,
        IDialogService dialogs,
        Action<string> onSubmitted,
        Action<string, bool> onNotify,
        bool canEditCustomer = false)
    {
        _apiClient = apiClient;
        _workflowService = workflowService;
        _dialogs = dialogs;
        _onSubmitted = onSubmitted;
        _onNotify = onNotify;
        _canEditCustomer = canEditCustomer;

        MaterialSearch = new OutboundMaterialSearchViewModel(
            _apiClient,
            id => Lines.Any(x => x.MaterialId == id),
            ToggleFrequentMaterial);

        Lines.CollectionChanged += (_, _) =>
        {
            RenumberLines();
            SyncFrequentPickedFlags();
            NotifySummaries();
        };
    }

    partial void OnCurrentStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStep0));
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        MaterialSearch.SetStepActive(value == 1);
    }

    public async Task EnsureCustomersLoadedAsync()
    {
        if (!_entitiesLoaded) _ = ReloadOperatingEntitiesAsync();
        _ = LoadRecentCustomersAsync();
        if (_customersLoaded) return;
        await (_customersLoadTask ??= ReloadCustomersInternalAsync());
    }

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
            // 经营主体选项加载失败不阻塞极速签收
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
            StatusMessage = $"加载客户失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditForm));
        MaterialSearch.CanInteract = CanEditForm;
    }

    partial void OnIsLockedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEditForm));
        MaterialSearch.CanInteract = CanEditForm;
    }

    partial void OnCustomerSearchTextChanged(string value) => ApplyCustomerFilter(SelectedCustomer?.Id);

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        if (_suppressCustomerSelectionSideEffects)
        {
            OnPropertyChanged(nameof(HasSelectedCustomer));
            OnPropertyChanged(nameof(SelectedCustomerName));
            SyncRecentCustomerSelection();
            return;
        }
        if (value is not null)
        {
            ApplyPartnerDefaultTaxMode(value.DefaultTaxMode);
        }
        else
        {
            HeaderTaxMode = string.Empty;
        }
        if (!_suppressDirty && value is not null && !string.IsNullOrWhiteSpace(value.OperatingEntityId))
        {
            RebuildOperatingEntityOptions(
                value.OperatingEntityId,
                !string.IsNullOrWhiteSpace(value.OperatingEntityName) ? value.OperatingEntityName : value.OperatingEntityShortName);
        }
        OnPropertyChanged(nameof(HasSelectedCustomer));
        OnPropertyChanged(nameof(SelectedCustomerName));
        NotifyTaxUiProperties();
        SyncRecentCustomerSelection();
        if (HasSelectedCustomer) HasError = false;
        MarkDirty();
        _ = LoadCustomerFrequentAsync(value?.Id);
        _ = RefreshBatchReferencePricesAsync();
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
        if (option is null || !CanEditForm) return;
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

    partial void OnHeaderTaxModeChanged(string value)
    {
        NotifyTaxUiProperties();
        if (TaxModes.IsExplicitDocumentMode(value))
        {
            var included = string.Equals(value, TaxModes.Included, StringComparison.Ordinal);
            foreach (var line in Lines) line.IsTaxIncluded = included;
        }
        NotifySummaries();
        MarkDirty();
    }

    private void ApplyPartnerDefaultTaxMode(string? rawMode)
    {
        var norm = TaxModes.NormalizePartnerDefault(rawMode);
        HeaderTaxMode = norm is TaxModes.Included or TaxModes.Excluded ? norm : string.Empty;
    }

    private void NotifyTaxUiProperties()
    {
        OnPropertyChanged(nameof(PartnerDefaultTaxMode));
        OnPropertyChanged(nameof(PartnerTaxBadgeText));
        OnPropertyChanged(nameof(ShowTaxSelector));
        OnPropertyChanged(nameof(NeedsExplicitTaxConfirm));
        OnPropertyChanged(nameof(ShowTaxUnselectedBanner));
        OnPropertyChanged(nameof(TaxUnselectedBannerText));
        OnPropertyChanged(nameof(IsHeaderTaxIncluded));
        OnPropertyChanged(nameof(IsHeaderTaxExcluded));
        OnPropertyChanged(nameof(HeaderTaxIncluded));
        OnPropertyChanged(nameof(HeaderTaxLabel));
    }

    partial void OnUnifiedDateChanged(DateTime value)
    {
        if (_syncingDates) return;
        _syncingDates = true;
        PickingDate = value;
        DepartureDate = value;
        ReceiptDate = value;
        _syncingDates = false;
        OnPropertyChanged(nameof(UnifiedDateText));
        MarkDirty();
    }

    partial void OnDepartureDateChanged(DateTime value) => OnPropertyChanged(nameof(UnifiedDateText));
    partial void OnUseAdvancedDatesChanged(bool value) => OnPropertyChanged(nameof(UnifiedDateText));

    partial void OnOrderTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsSaleType));
        OnPropertyChanged(nameof(IsSampleType));
        OnPropertyChanged(nameof(IsGiftType));
        OnPropertyChanged(nameof(IsReceivableType));
        NotifyTaxUiProperties();
        MarkDirty();
    }

    partial void OnOrderCodeChanged(string value) => MarkDirty();
    partial void OnRemarkChanged(string value) => MarkDirty();

    [RelayCommand]
    private void SelectOrderType(string type)
    {
        if (CanEditForm && OutboundTypes.IsValid(type)) OrderType = type;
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
        if (target >= 1)
        {
            if (!HasSelectedCustomer)
            {
                CurrentStep = 0;
                ShowValidationAlert("请先选择客户", "请先在第一步选好客户，再进入下一步选货物。");
                return;
            }
            if (string.IsNullOrWhiteSpace(OrderCode))
            {
                CurrentStep = 0;
                ShowValidationAlert("请填写送货单号", "请照纸质送货单填写单号（也可以点旁边的「自动号」生成）。");
                return;
            }
            if (IsReceivableType && !TaxModes.IsExplicitDocumentMode(HeaderTaxMode))
            {
                CurrentStep = 0;
                ShowValidationAlert("请选择计税方式", "该客户尚未设置明确默认计税方式（或为混合计税），请先选择本单「含税」或「未税」。");
                return;
            }
            var checkDate = UseAdvancedDates ? DepartureDate : UnifiedDate;
            if (BeijingTime.StartOfDayUnix(checkDate) > BeijingTime.Now.ToUnixTimeSeconds())
            {
                CurrentStep = 0;
                ShowValidationAlert("日期不能晚于今天", "发货 / 签收日期不能超过今天，请修改后再继续。");
                return;
            }
        }
        if (target == 2 && Lines.Count == 0)
        {
            CurrentStep = 1;
            ShowValidationAlert("请先选择货物", "请先挑选至少一种签收货物，再进入下一步核对金额。");
            return;
        }

        HasError = false;
        CurrentStep = Math.Clamp(target, 0, 2);
        StatusMessage = CurrentStep switch
        {
            0 => "第一步：确认客户、单号与发货日期。",
            1 => "第二步：可按型号、名称、规格搜索全库货物，点击明细行或「+ 选上」即可加入右侧。",
            _ => "第三步：核对数量、单价和总金额，无误后点右下角「确认极速签收」。"
        };

        if (CurrentStep == 2)
        {
            _ = RefreshBatchReferencePricesAsync();
        }
    }

    [RelayCommand]
    private void NextFromStep0() => GoToStep("1");

    [RelayCommand]
    private void NextFromStep1() => GoToStep("2");

    private void ApplyCustomerFilter(string? preserveId)
    {
        var currentSelectedId = SelectedCustomer?.Id;
        var kw = CustomerSearchText?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(kw)
            ? _allCustomers
            : _allCustomers.Where(c =>
                c.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || c.Code.Contains(kw, StringComparison.OrdinalIgnoreCase)).ToList();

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

    private async Task LoadCustomerFrequentAsync(string? customerId)
    {
        _frequentCts?.Cancel();
        _frequentCts?.Dispose();
        _frequentCts = null;

        if (string.IsNullOrWhiteSpace(customerId))
        {
            MaterialSearch.ClearForNoCustomer();
            IsLoadingFrequent = false;
            return;
        }

        _frequentCts = new CancellationTokenSource();
        var ct = _frequentCts.Token;
        IsLoadingFrequent = true;
        MaterialSearch.BeginCustomerFrequentLoad();
        try
        {
            var items = await _apiClient.GetCustomerMaterialsAsync(customerId, null, 80, ct);
            if (ct.IsCancellationRequested) return;
            MaterialSearch.CompleteCustomerFrequentLoad(items, succeeded: true);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (!ct.IsCancellationRequested)
            {
                MaterialSearch.CompleteCustomerFrequentLoad([], succeeded: false);
            }
        }
        finally
        {
            if (!ct.IsCancellationRequested) IsLoadingFrequent = false;
        }
    }

    private void SyncFrequentPickedFlags()
    {
        var pickedIds = Lines.Select(x => x.MaterialId).ToHashSet(StringComparer.Ordinal);
        MaterialSearch.SyncPickedFlags(pickedIds);
    }

    [RelayCommand]
    private void GenerateSuggestedCode()
    {
        if (!CanEditForm) return;
        OrderCode = $"O-FAST-{BeijingTime.Now:yyyyMMdd-HHmmss}";
    }

    [RelayCommand]
    private void ToggleFrequentMaterial(FrequentMaterialOptionVm? option)
    {
        if (option is null || !CanEditForm) return;
        var existing = Lines.FirstOrDefault(x => x.MaterialId == option.MaterialId);
        if (existing is not null)
        {
            Lines.Remove(existing);
            MarkDirty();
            StatusMessage = $"已取消选择「{option.Name}」。";
        }
        else
        {
            if (AddLine(option.MaterialSnapshot))
            {
                HasError = false;
                StatusMessage = string.IsNullOrWhiteSpace(option.Model)
                    ? $"已选上「{option.Name}」。"
                    : $"已选上「{option.Name}（{option.Model}）」。";
                _ = RefreshBatchReferencePricesAsync();
            }
        }
    }

    [RelayCommand]
    private void AddFrequentMaterial(OutboundCustomerMaterialItem? item)
    {
        if (item is null || !CanEditForm) return;
        var mat = new MaterialItem
        {
            Id = item.MaterialId,
            Name = item.Name,
            Model = item.Model,
            Specification = item.Specification,
            Unit = item.Unit,
            Material = item.Material,
            SurfaceTreatment = item.SurfaceTreatment,
            StrengthGrade = item.StrengthGrade
        };
        if (AddLine(mat))
        {
            _ = RefreshBatchReferencePricesAsync();
        }
    }

    [RelayCommand]
    private void IncrementQuantity(FastReceiptLineItem? line)
    {
        if (line is null || !CanEditForm) return;
        line.Quantity = line.Quantity is > 0m ? Math.Round(line.Quantity.Value + 1m, 3) : 1m;
    }

    [RelayCommand]
    private void DecrementQuantity(FastReceiptLineItem? line)
    {
        if (line is null || !CanEditForm) return;
        if (line.Quantity is > 1m) line.Quantity = Math.Round(line.Quantity.Value - 1m, 3);
    }

    [RelayCommand]
    private void RemoveLine(FastReceiptLineItem? line)
    {
        if (line is null || !CanEditForm) return;
        Lines.Remove(line);
        MarkDirty();
    }

    [RelayCommand]
    private void ShowLinePriceHistory(FastReceiptLineItem? line)
    {
        if (line is null) return;
        _dialogs.ShowMaterialPriceHistory(line.MaterialSnapshot, SelectedCustomer?.Id);
    }

    public async Task<IReadOnlyList<PriceHistoryTagItem>> LoadLinePriceHistoryAsync(
        FastReceiptLineItem? line,
        CancellationToken ct = default)
    {
        if (line is null || !HasSelectedCustomer)
        {
            return [];
        }
        var list = await _apiClient.GetMaterialPricesAsync(line.MaterialId, SelectedCustomer!.Id, ct);
        return OutboundDomainHelper.SortPricesForDisplay(list)
            .Select(PriceHistoryTagItem.FromMaterialPrice)
            .ToList();
    }

    public void ApplyHistoricalPrice(FastReceiptLineItem? line, PriceHistoryTagItem? tag)
    {
        if (!CanEditForm || line is null || tag is null) return;
        line.SetPrice(tag.Price);
        NotifySummaries();
        MarkDirty();
        HasError = false;
        StatusMessage = $"已将「{line.Name}」单价设为 ¥{OutboundDomainHelper.FormatMoney3(tag.Price)}。";
    }

    public async Task<bool> DeleteHistoricalPriceAsync(FastReceiptLineItem? line, PriceHistoryTagItem? tag)
    {
        if (!CanEditForm || line is null || tag is null || !tag.CanDelete || !HasSelectedCustomer)
        {
            return false;
        }
        var customerId = !string.IsNullOrWhiteSpace(tag.PartnerId) ? tag.PartnerId : SelectedCustomer!.Id;
        var priceStr = OutboundDomainHelper.FormatMoney3(tag.Price);
        if (!_dialogs.Confirm("删除价格确认", $"确认永久删除物料「{line.Name}」的历史单价 ¥{priceStr} 吗？", warning: true))
        {
            return false;
        }

        try
        {
            await _apiClient.DeleteMaterialPriceAsync(line.MaterialId, customerId, tag.Price);
            HasError = false;
            StatusMessage = $"已删除「{line.Name}」的历史单价 ¥{priceStr}。";
            _ = RefreshBatchReferencePricesAsync();
            return true;
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"删除历史单价失败：{ApiErrorFormatter.Format(ex)}";
            return false;
        }
    }

    [RelayCommand]
    private async Task RefreshBatchReferencePricesAsync()
    {
        _priceCts?.Cancel();
        _priceCts?.Dispose();
        _priceCts = null;

        if (!HasSelectedCustomer || Lines.Count == 0) return;

        _priceCts = new CancellationTokenSource();
        var ct = _priceCts.Token;
        var customerId = SelectedCustomer!.Id;
        var matIds = Lines.Select(x => x.MaterialId).Distinct().ToList();

        foreach (var line in Lines) line.ReferenceHint = "正在查参考价……";

        try
        {
            var refs = await _apiClient.GetLatestMaterialPricesAsync(customerId, matIds, ct);
            if (ct.IsCancellationRequested) return;
            var map = refs.ToDictionary(x => x.MaterialId, StringComparer.Ordinal);
            foreach (var line in Lines)
            {
                if (map.TryGetValue(line.MaterialId, out var r) && r.HasPrice && r.Price > 0)
                {
                    var src = r.SourceType == "material_quote" ? "报价单" : "历史价";
                    line.ReferencePrice = r.Price;
                    line.ReferenceHint = $"{src} ¥{r.Price:0.###}";
                }
                else
                {
                    line.ReferencePrice = null;
                    line.ReferenceHint = "暂无历史价";
                }
            }
            NotifySummaries();
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            foreach (var line in Lines) line.ReferenceHint = "参考价查询失败";
        }
    }

    [RelayCommand]
    private void ApplyAllReferencePrices()
    {
        if (!CanEditForm) return;
        var applied = 0;
        foreach (var line in Lines)
        {
            if (line.ReferencePrice is > 0)
            {
                line.Price = line.ReferencePrice.Value;
                applied++;
            }
        }
        NotifySummaries();
        StatusMessage = applied > 0 ? $"已为 {applied} 种货物带入客户参考价。" : "当前没有可带入的参考价。";
    }

    [RelayCommand]
    private void PickAttachments()
    {
        if (!CanEditForm) return;
        var files = _dialogs.PickImageFiles("选择纸质回单照片（可多选）");
        if (files is not null) AddAttachmentFiles(files);
    }

    public void AddAttachmentFiles(IEnumerable<string> paths)
    {
        if (!CanEditForm) return;
        var existing = Attachments.Select(a => a.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p) || !File.Exists(p)) continue;
            var ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp")) continue;
            if (existing.Add(p))
            {
                Attachments.Add(new LocalAttachmentItem(p, Path.GetFileName(p)));
                MarkDirty();
            }
        }
    }

    [RelayCommand]
    private void RemoveAttachment(LocalAttachmentItem? item)
    {
        if (item is null || !CanEditForm) return;
        Attachments.Remove(item);
        MarkDirty();
    }

    [RelayCommand]
    private void ResetForm()
    {
        if (IsBusy) return;
        if (IsDirty && !IsLocked && !_dialogs.Confirm("重新填写", "确定要清空当前内容重新开始吗？", warning: true))
        {
            return;
        }
        ResetFormCore();
    }

    private void ResetFormCore()
    {
        _suppressDirty = true;
        IsLocked = false;
        CurrentStep = 0;
        OrderCode = $"O-{BeijingTime.CurrentMonthPrefix()}-";
        OrderType = OutboundTypes.Sale;
        ApplyPartnerDefaultTaxMode(SelectedCustomer?.DefaultTaxMode);
        Remark = string.Empty;
        UseAdvancedDates = false;
        _syncingDates = true;
        var today = BeijingTime.Today;
        UnifiedDate = today;
        PickingDate = today;
        PackingDate = null;
        WeighingDate = null;
        DepartureDate = today;
        ReceiptDate = today;
        _syncingDates = false;
        Lines.Clear();
        Attachments.Clear();
        MaterialSearch.ResetFiltersToDefault();
        HasError = false;
        StatusMessage = "第一步：先选客户并核对纸单单号与日期。";
        IsDirty = false;
        _suppressDirty = false;
        NotifySummaries();
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (!CanEditForm) return;

        for (var i = 0; i < Lines.Count; i++)
        {
            if (Lines[i].HasInvalidQuantity || Lines[i].Quantity is not > 0m)
            {
                CurrentStep = 2;
                var msg = string.IsNullOrWhiteSpace(Lines[i].QuantityText)
                    ? $"请填写第 {i + 1} 行「{Lines[i].PrimaryDisplay}（{Lines[i].Name}）」的数量。"
                    : $"第 {i + 1} 行「{Lines[i].PrimaryDisplay}（{Lines[i].Name}）」的数量必须为大于 0 的纯数字。";
                ShowValidationAlert("请检查签收单信息", msg);
                return;
            }
            if (Lines[i].HasInvalidPrice || Lines[i].Price < 0m)
            {
                CurrentStep = 2;
                ShowValidationAlert("请检查签收单信息", $"第 {i + 1} 行「{Lines[i].PrimaryDisplay}（{Lines[i].Name}）」的单价格式无效（仅支持非负数字）。");
                return;
            }
        }

        if (IsReceivableType && !TaxModes.IsExplicitDocumentMode(HeaderTaxMode))
        {
            CurrentStep = 0;
            ShowValidationAlert("请选择计税方式", "该客户尚未设置明确默认计税方式（或为混合计税），请先在第一步选择本单「含税」或「未税」。");
            return;
        }

        var request = BuildRequest(annexUrls: null);
        var issue = OutboundWorkflowService.ValidateFastDepartureRequest(request);
        if (issue is not null)
        {
            if (issue.Field is "code" or "type" or "customer" or "picking" or "packing" or "weighing" or "departure" or "receipt")
            {
                CurrentStep = 0;
            }
            else if (Lines.Count == 0)
            {
                CurrentStep = 1;
            }
            ShowValidationAlert("请检查签收单信息", issue.Message);
            return;
        }

        string? savePartnerDefaultMode = null;
        if (NeedsExplicitTaxConfirm)
        {
            var includedLines = Lines.Where(x => x.IsTaxIncluded).ToList();
            var excludedLines = Lines.Where(x => !x.IsTaxIncluded).ToList();
            var taxConfirm = _dialogs.ShowTaxConfirmDialog(new TaxConfirmRequest(
                PartnerKindLabel: "客户",
                PartnerName: SelectedCustomer!.Name,
                PartnerDefaultTaxMode: PartnerDefaultTaxMode,
                HeaderTaxMode: request.TaxMode ?? TaxModes.Included,
                IncludedLineCount: includedLines.Count,
                ExcludedLineCount: excludedLines.Count,
                IncludedAmount: includedLines.Sum(x => x.Subtotal),
                ExcludedAmount: excludedLines.Sum(x => x.Subtotal),
                CanSavePartnerDefault: _canEditCustomer,
                ExtraWarning: UnpricedCount > 0 ? $"提醒：有 {UnpricedCount} 种货物单价为 0，将按 0 元提交。" : null,
                ConfirmButtonText: "确认极速签收"));
            if (!taxConfirm.Confirmed)
            {
                return;
            }
            savePartnerDefaultMode = taxConfirm.SavePartnerDefaultMode;
        }
        else
        {
            var confirmMsg =
                $"请最后核对一遍单据信息：\r\n\r\n" +
                $"单号：{request.Code}\r\n" +
                $"客户：{SelectedCustomer!.Name}\r\n" +
                (SelectedOperatingEntity is not null && !string.IsNullOrWhiteSpace(SelectedOperatingEntity.DisplayName) ? $"我方交易主体：{SelectedOperatingEntity.DisplayName}\r\n" : string.Empty) +
                $"类型：{request.Type}（{(IsHeaderTaxExcluded ? "未税" : "含税")}）\r\n" +
                $"货物：{Lines.Count} 种 / 合计 {TotalQuantity:0.###}\r\n" +
                $"总金额：¥ {TotalAmount:0.00}（开票池 ¥ {TaxableAmount:0.00}）\r\n" +
                (UnpricedCount > 0 ? $"提醒：有 {UnpricedCount} 种货物单价为 0，将按 0 元提交。\r\n" : string.Empty) +
                "\r\n提交后会直接完成签收并记入客户应收账款，确认提交吗？";

            if (!_dialogs.Confirm("确认极速签收", confirmMsg, warning: true))
            {
                return;
            }
        }

        IsBusy = true;
        HasError = false;
        try
        {
            List<string>? uploadedAnnex = null;
            if (Attachments.Count > 0)
            {
                uploadedAnnex = new List<string>(Attachments.Count);
                for (var i = 0; i < Attachments.Count; i++)
                {
                    StatusMessage = $"正在上传纸质回单照片（第 {i + 1}/{Attachments.Count} 张）……";
                    var url = await _apiClient.UploadScopedImageAsync(Attachments[i].FullPath, ClientConstants.OutboundReceiptImageScope);
                    uploadedAnnex.Add(url);
                }
            }

            request.Annex = uploadedAnnex is { Count: > 0 } ? uploadedAnnex : null;
            StatusMessage = "正在提交签收并核验结果……";

            var result = await _workflowService.SubmitFastDepartureWithVerificationAsync(request);
            switch (result.Outcome)
            {
                case FastDepartureOutcome.ConfirmedSuccess:
                case FastDepartureOutcome.RecoveredAfterUncertainResponse:
                    if (!string.IsNullOrWhiteSpace(savePartnerDefaultMode) && SelectedCustomer is not null)
                    {
                        await PartnerTaxHelper.TrySavePartnerDefaultTaxModeAsync(
                            _apiClient,
                            _dialogs,
                            isCustomer: true,
                            SelectedCustomer.Id,
                            SelectedCustomer.Name,
                            savePartnerDefaultMode);
                        SelectedCustomer.DefaultTaxMode = TaxModes.NormalizePartnerDefault(savePartnerDefaultMode);
                    }
                    _dialogs.ShowInfo("极速签收成功", result.Message);
                    var completedCode = request.Code;
                    ResetFormCore();
                    _ = LoadRecentCustomersAsync();
                    _onSubmitted(completedCode);
                    break;

                case FastDepartureOutcome.RejectedByServer:
                    HasError = true;
                    StatusMessage = result.Message;
                    _dialogs.ShowWarning("未能提交", result.Message);
                    break;

                case FastDepartureOutcome.ConfirmedSuccessButVerifyFailed:
                case FastDepartureOutcome.UncertainLockRequired:
                    HasError = true;
                    IsLocked = true;
                    IsDirty = false;
                    StatusMessage = result.Message;
                    _dialogs.ShowWarning("请先回列表核对（已锁定防重复）", result.Message);
                    _onNotify(result.Message, true);
                    break;
            }
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"提交中断：{ApiErrorFormatter.Format(ex)}";
            _dialogs.ShowError("提交中断", StatusMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private FastOutboundRequest BuildRequest(List<string>? annexUrls)
    {
        var depDate = UseAdvancedDates ? DepartureDate : UnifiedDate;
        var pickDate = UseAdvancedDates ? PickingDate : UnifiedDate;
        var recDate = UseAdvancedDates ? ReceiptDate : UnifiedDate;

        return new FastOutboundRequest
        {
            Code = OrderCode?.Trim() ?? string.Empty,
            Type = OrderType,
            CustomerId = SelectedCustomer?.Id ?? string.Empty,
            OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
            DepartureTime = BeijingTime.FormatDate(depDate),
            PickingTime = BeijingTime.FormatDate(pickDate),
            PackingTime = UseAdvancedDates && PackingDate.HasValue ? BeijingTime.FormatDate(PackingDate.Value) : null,
            WeighingTime = UseAdvancedDates && WeighingDate.HasValue ? BeijingTime.FormatDate(WeighingDate.Value) : null,
            ReceiptTime = BeijingTime.FormatDate(recDate),
            TaxMode = TaxModes.IsExplicitDocumentMode(HeaderTaxMode) ? HeaderTaxMode : TaxModes.Included,
            Annex = annexUrls,
            Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
            Materials = Lines.Select(l => new FastOutboundMaterialRequest
            {
                MaterialId = l.MaterialId,
                Price = l.Price,
                Quantity = l.Quantity ?? 0m,
                TaxMode = l.TaxMode
            }).ToList()
        };
    }

    private bool AddLine(MaterialItem material)
    {
        if (Lines.Any(x => x.MaterialId == material.Id))
        {
            StatusMessage = $"「{material.Name}（{material.Model}）」已经选过了。";
            return false;
        }
        var line = new FastReceiptLineItem
        {
            MaterialId = material.Id,
            Name = material.Name,
            Model = material.Model,
            Specification = material.Specification,
            Unit = material.Unit,
            MaterialSnapshot = material,
            Quantity = null,
            Price = 0m,
            IsTaxIncluded = !IsHeaderTaxExcluded
        };
        line.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(FastReceiptLineItem.Quantity)
                or nameof(FastReceiptLineItem.Price)
                or nameof(FastReceiptLineItem.IsTaxIncluded))
            {
                NotifySummaries();
                MarkDirty();
            }
        };
        Lines.Add(line);
        MarkDirty();
        return true;
    }

    private void RenumberLines()
    {
        for (var i = 0; i < Lines.Count; i++) Lines[i].Index = i + 1;
    }

    private void NotifySummaries()
    {
        OnPropertyChanged(nameof(LinesCount));
        OnPropertyChanged(nameof(TotalQuantity));
        OnPropertyChanged(nameof(TotalAmount));
        OnPropertyChanged(nameof(TaxableAmount));
        OnPropertyChanged(nameof(UnpricedCount));
        OnPropertyChanged(nameof(FormattedTotalAmount));
        OnPropertyChanged(nameof(FormattedTaxableAmount));
        OnPropertyChanged(nameof(UnpricedReminder));
        OnPropertyChanged(nameof(NextToStep2Text));
        OnPropertyChanged(nameof(SummaryBanner));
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
        _priceCts?.Cancel();
        _priceCts?.Dispose();
        _recentCustomersCts?.Cancel();
        _recentCustomersCts?.Dispose();
    }
}
