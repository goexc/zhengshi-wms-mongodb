using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;
using ZhengshiWMS.Linux.App.ViewModels;

namespace ZhengshiWMS.Linux.App.Modules.Outbound;

public sealed partial class FastReceiptLineItem : ObservableObject
{
    private bool _syncingQuantity;
    private bool _syncingPrice;

    public string MaterialId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string Specification { get; init; } = string.Empty;
    public string Unit { get; init; } = string.Empty;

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
    public bool HasReferencePrice => ReferencePrice is > 0m;
    public string PrimaryDisplay => string.IsNullOrWhiteSpace(Model) ? Name : Model;
    public string SecondaryDisplay => string.IsNullOrWhiteSpace(Specification) ? Name : $"{Name} · {Specification}";
    public decimal Subtotal => Math.Round((Quantity ?? 0m) * Price, 3, MidpointRounding.AwayFromZero);
    public string SubtotalText => $"¥{Subtotal:0.000}";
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
        finally { _syncingPrice = false; }
        OnPropertyChanged(nameof(Subtotal));
        OnPropertyChanged(nameof(SubtotalText));
    }

    partial void OnReferencePriceChanged(decimal? value) => OnPropertyChanged(nameof(HasReferencePrice));

    partial void OnQuantityChanged(decimal? value)
    {
        if (!_syncingQuantity)
        {
            _syncingQuantity = true;
            try
            {
                HasInvalidQuantity = false;
                QuantityText = value.HasValue ? value.Value.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
            }
            finally { _syncingQuantity = false; }
        }
        OnPropertyChanged(nameof(Subtotal));
        OnPropertyChanged(nameof(SubtotalText));
    }

    partial void OnQuantityTextChanged(string value)
    {
        if (_syncingQuantity) return;
        _syncingQuantity = true;
        try
        {
            var trimmed = value?.Trim();
            if (string.IsNullOrEmpty(trimmed)) { HasInvalidQuantity = false; Quantity = null; }
            else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed) && parsed > 0m)
            {
                HasInvalidQuantity = false;
                Quantity = Math.Round(parsed, 3, MidpointRounding.AwayFromZero);
            }
            else { HasInvalidQuantity = true; Quantity = null; }
        }
        finally { _syncingQuantity = false; }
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
            finally { _syncingPrice = false; }
        }
        OnPropertyChanged(nameof(Subtotal));
        OnPropertyChanged(nameof(SubtotalText));
    }

    partial void OnPriceTextChanged(string value)
    {
        if (_syncingPrice) return;
        _syncingPrice = true;
        try
        {
            var trimmed = value?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(trimmed)) { HasInvalidPrice = false; Price = 0m; }
            else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed) && parsed >= 0m)
            {
                HasInvalidPrice = false;
                Price = Math.Round(parsed, 4, MidpointRounding.AwayFromZero);
            }
            else { HasInvalidPrice = true; }
        }
        finally { _syncingPrice = false; }
    }
}

public sealed partial class FastReceiptViewModel : ObservableObject, INavigationAware, INavigationGuard, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly OutboundWorkflowService _workflowService;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action<string> _onSubmitted;
    private readonly Action<string, bool> _onNotify;
    private readonly bool _canEditCustomer;

    private List<CustomerItem> _allCustomers = [];
    private List<OperatingEntityOption> _allOperatingEntities = [];
    private CancellationTokenSource? _frequentCts;
    private bool _customersLoaded;
    private bool _entitiesLoaded;
    private bool _suppressDirty;

    public ObservableCollection<CustomerItem> FilteredCustomers { get; } = [];
    public ObservableCollection<RecentCustomerOptionVm> RecentCustomers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityOptions { get; } = [];
    public OutboundMaterialSearchViewModel MaterialSearch { get; }
    public ObservableCollection<FastReceiptLineItem> Lines { get; } = [];
    public ObservableCollection<LocalAttachmentItem> Attachments { get; } = [];

    [ObservableProperty] private int _currentStep;
    [ObservableProperty] private string _orderCode = $"O-{BeijingTime.CurrentMonthPrefix()}-";
    [ObservableProperty] private string _orderType = OutboundTypes.Sale;
    [ObservableProperty] private string _customerSearchText = string.Empty;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private string _headerTaxMode = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private string _unifiedDateText = BeijingTime.FormatDate(BeijingTime.Today);

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isLocked;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private string _statusMessage = "第一步：选择客户并核对纸单单号、日期与计税方式（提交后直接入账，遇异常自动在线复核并锁定防重）。";
    [ObservableProperty] private bool _hasError;

    public bool IsStep0 => CurrentStep == 0;
    public bool IsStep1 => CurrentStep == 1;
    public bool IsStep2 => CurrentStep == 2;
    public bool CanEditForm => !IsBusy && !IsLocked;
    public bool HasSelectedCustomer => SelectedCustomer is not null && !string.IsNullOrWhiteSpace(SelectedCustomer.Id);
    public bool HasRecentCustomers => RecentCustomers.Count > 0;
    public string SelectedCustomerName => SelectedCustomer?.Name ?? "尚未选择客户";
    public string PartnerDefaultTaxMode => TaxModes.NormalizePartnerDefault(SelectedCustomer?.DefaultTaxMode);
    public string PartnerTaxBadgeText => $"客户档案：{TaxModes.PartnerFullLabel(PartnerDefaultTaxMode)}";
    public bool IsReceivableType => OutboundDomainHelper.IsReceivableType(OrderType);
    public bool ShowTaxSelector => HasSelectedCustomer && IsReceivableType;
    public bool NeedsExplicitTaxConfirm => HasSelectedCustomer && IsReceivableType && TaxModes.PartnerRequiresExplicitConfirm(PartnerDefaultTaxMode);
    public bool IsHeaderTaxIncluded => string.Equals(HeaderTaxMode, TaxModes.Included, StringComparison.Ordinal);
    public bool IsHeaderTaxExcluded => string.Equals(HeaderTaxMode, TaxModes.Excluded, StringComparison.Ordinal);

    public bool IsSaleType => OrderType == OutboundTypes.Sale;
    public bool IsSampleType => OrderType == OutboundTypes.Sample;
    public bool IsGiftType => OrderType == OutboundTypes.Gift;

    public decimal TotalQuantity => Lines.Sum(x => x.Quantity ?? 0m);
    public decimal TotalAmount => Lines.Sum(x => x.Subtotal);
    public decimal TaxableAmount => Lines.Where(x => x.IsTaxIncluded).Sum(x => x.Subtotal);
    public int UnpricedCount => Lines.Count(x => x.Price <= 0m);
    public string NextToStep2Text => Lines.Count > 0 ? $"下一步：填数量与单价（已选 {Lines.Count} 种）→" : "请先选至少 1 种货物";
    public string SummaryBanner => $"共 {Lines.Count} 种 · 总数量 {TotalQuantity:0.###} · 总金额 ¥{TotalAmount:0.00} · 入开票池 ¥{TaxableAmount:0.00}";

    public bool HasUnsavedChanges => IsDirty && !IsBusy && !IsLocked;
    public string UnsavedChangesPrompt => "当前极速签收单有未提交内容，确定离开并放弃吗？";

    public FastReceiptViewModel(
        IWmsApiClient apiClient,
        OutboundWorkflowService workflowService,
        ILinuxDialogService dialogs,
        Action<string> onSubmitted,
        Action<string, bool> onNotify,
        bool canEditCustomer)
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
            ToggleMaterialOption);

        Lines.CollectionChanged += (_, _) =>
        {
            RenumberLines();
            MaterialSearch.SyncPickedFlags(Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal));
            NotifySummaries();
        };
        RecentCustomers.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRecentCustomers));
    }

    partial void OnCurrentStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStep0));
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        MaterialSearch.SetStepActive(value == 1);
        if (value == 2) _ = FetchLatestReferencePricesAsync();
    }

    partial void OnIsBusyChanged(bool value) { OnPropertyChanged(nameof(CanEditForm)); MaterialSearch.CanInteract = CanEditForm; }
    partial void OnIsLockedChanged(bool value) { OnPropertyChanged(nameof(CanEditForm)); MaterialSearch.CanInteract = CanEditForm; }

    partial void OnOrderTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsSaleType));
        OnPropertyChanged(nameof(IsSampleType));
        OnPropertyChanged(nameof(IsGiftType));
        OnPropertyChanged(nameof(IsReceivableType));
        OnPropertyChanged(nameof(ShowTaxSelector));
        OnPropertyChanged(nameof(NeedsExplicitTaxConfirm));
        MarkDirty();
    }

    partial void OnHeaderTaxModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsHeaderTaxIncluded));
        OnPropertyChanged(nameof(IsHeaderTaxExcluded));
        if (TaxModes.IsExplicitDocumentMode(value))
        {
            var inc = value == TaxModes.Included;
            foreach (var line in Lines) line.IsTaxIncluded = inc;
            NotifySummaries();
        }
        MarkDirty();
    }

    partial void OnCustomerSearchTextChanged(string value) => ApplyCustomerFilter(SelectedCustomer?.Id);

    partial void OnSelectedCustomerChanged(CustomerItem? value)
    {
        OnPropertyChanged(nameof(HasSelectedCustomer));
        OnPropertyChanged(nameof(SelectedCustomerName));
        OnPropertyChanged(nameof(PartnerDefaultTaxMode));
        OnPropertyChanged(nameof(PartnerTaxBadgeText));
        OnPropertyChanged(nameof(ShowTaxSelector));
        OnPropertyChanged(nameof(NeedsExplicitTaxConfirm));

        if (value is null || string.IsNullOrWhiteSpace(value.Id))
        {
            MaterialSearch.ClearForNoCustomer();
            return;
        }

        var norm = TaxModes.NormalizePartnerDefault(value.DefaultTaxMode);
        HeaderTaxMode = norm is TaxModes.Included or TaxModes.Excluded ? norm : string.Empty;

        if (!string.IsNullOrWhiteSpace(value.OperatingEntityId))
        {
            var found = OperatingEntityOptions.FirstOrDefault(x => x.Id == value.OperatingEntityId);
            if (found is not null) SelectedOperatingEntity = found;
        }

        MarkDirty();
        _ = LoadCustomerFrequentAsync(value.Id);
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        await EnsureMasterDataLoadedAsync();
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
            catch { }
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
            var list = await _apiClient.GetRecentCustomersAsync(days: 5, limit: 6);
            RecentCustomers.Clear();
            foreach (var r in list) RecentCustomers.Add(new RecentCustomerOptionVm(r));
        }
        catch { }
    }

    private async Task LoadCustomerFrequentAsync(string customerId)
    {
        _frequentCts?.Cancel();
        _frequentCts?.Dispose();
        _frequentCts = new CancellationTokenSource();
        var ct = _frequentCts.Token;

        MaterialSearch.BeginCustomerFrequentLoad();
        try
        {
            var mats = await _apiClient.GetCustomerMaterialsAsync(customerId, limit: 60, ct: ct);
            if (!ct.IsCancellationRequested) MaterialSearch.CompleteCustomerFrequentLoad(mats, succeeded: true);
        }
        catch
        {
            if (!ct.IsCancellationRequested) MaterialSearch.CompleteCustomerFrequentLoad([], succeeded: false);
        }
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

    private void ToggleMaterialOption(FrequentMaterialOptionVm opt)
    {
        if (!CanEditForm) return;
        var existing = Lines.FirstOrDefault(x => x.MaterialId == opt.MaterialId);
        if (existing is not null)
        {
            Lines.Remove(existing);
            MarkDirty();
            return;
        }
        var line = new FastReceiptLineItem
        {
            MaterialId = opt.MaterialId,
            Name = opt.Name,
            Model = opt.Model,
            Specification = opt.Specification,
            Unit = opt.Unit,
            Quantity = null, // 不默认填 1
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
    }

    private async Task FetchLatestReferencePricesAsync()
    {
        if (!HasSelectedCustomer || Lines.Count == 0) return;
        try
        {
            var ids = Lines.Select(l => l.MaterialId).Distinct().ToList();
            var latest = await _apiClient.GetLatestMaterialPricesAsync(SelectedCustomer!.Id, ids);
            var map = latest.GroupBy(x => x.MaterialId).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (var line in Lines)
            {
                if (map.TryGetValue(line.MaterialId, out var p) && p.HasPrice && p.Price > 0m)
                {
                    line.ReferencePrice = p.Price;
                    line.ReferenceHint = $"参考价 ¥{p.Price:0.###}（{OutboundDomainHelper.PriceSourceLabel(p.SourceType)}）";
                }
                else
                {
                    line.ReferencePrice = null;
                    line.ReferenceHint = "暂无历史参考价";
                }
            }
        }
        catch { }
    }

    [RelayCommand]
    private void PickRecentCustomer(RecentCustomerOptionVm? item)
    {
        if (item is null || !CanEditForm) return;
        SelectedCustomer = _allCustomers.FirstOrDefault(c => c.Id == item.CustomerId)
                           ?? new CustomerItem { Id = item.CustomerId, Name = item.CustomerName };
    }

    [RelayCommand]
    private void SelectOrderType(string? type)
    {
        if (CanEditForm && !string.IsNullOrWhiteSpace(type) && OutboundTypes.IsValid(type)) OrderType = type;
    }

    [RelayCommand]
    private void SelectTaxMode(string? mode)
    {
        if (CanEditForm && TaxModes.IsExplicitDocumentMode(mode)) HeaderTaxMode = mode!;
    }

    [RelayCommand]
    private async Task GoStepAsync(string? stepText)
    {
        if (!int.TryParse(stepText, out var step)) return;
        if (step >= 1 && !HasSelectedCustomer)
        {
            await _dialogs.ShowWarningAsync("请先选择客户", "请先在第一步选择客户。");
            return;
        }
        if (step == 2 && Lines.Count == 0)
        {
            await _dialogs.ShowWarningAsync("请先挑选货物", "请至少选择一种货物后再进入第三步。");
            return;
        }
        CurrentStep = Math.Clamp(step, 0, 2);
    }

    [RelayCommand]
    private void ApplyReferencePrice(FastReceiptLineItem? line)
    {
        if (line is not null && CanEditForm && line.ReferencePrice is > 0m)
        {
            line.SetPrice(line.ReferencePrice.Value);
        }
    }

    [RelayCommand]
    private void ApplyAllReferencePrices()
    {
        if (!CanEditForm) return;
        foreach (var line in Lines)
        {
            if (line.Price <= 0m && line.ReferencePrice is > 0m)
            {
                line.SetPrice(line.ReferencePrice.Value);
            }
        }
    }

    [RelayCommand]
    private void RemoveLine(FastReceiptLineItem? line)
    {
        if (line is not null && CanEditForm) { Lines.Remove(line); MarkDirty(); }
    }

    [RelayCommand]
    private async Task PickAttachmentsAsync()
    {
        if (!CanEditForm) return;
        var files = await _dialogs.PickImageFilesAsync("选择纸质回单照片（可多选）");
        if (files is null) return;
        var existing = Attachments.Select(a => a.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var p in files)
        {
            if (File.Exists(p) && existing.Add(p))
            {
                Attachments.Add(new LocalAttachmentItem(p, Path.GetFileName(p)));
                MarkDirty();
            }
        }
    }

    [RelayCommand]
    private void RemoveAttachment(LocalAttachmentItem? item)
    {
        if (item is not null && CanEditForm) { Attachments.Remove(item); MarkDirty(); }
    }

    [RelayCommand]
    private async Task ResetFormAsync()
    {
        if (IsBusy) return;
        if (IsDirty && !IsLocked && !await _dialogs.ConfirmAsync("重置极速签收表单", "确定清空当前内容重新开始吗？", warning: true))
        {
            return;
        }
        ResetCore();
    }

    private void ResetCore()
    {
        _suppressDirty = true;
        IsLocked = false;
        CurrentStep = 0;
        OrderCode = $"O-{BeijingTime.CurrentMonthPrefix()}-";
        OrderType = OutboundTypes.Sale;
        UnifiedDateText = BeijingTime.FormatDate(BeijingTime.Today);
        Remark = string.Empty;
        Lines.Clear();
        Attachments.Clear();
        HasError = false;
        StatusMessage = "第一步：选择客户并核对纸单单号、日期与计税方式。";
        IsDirty = false;
        _suppressDirty = false;
        NotifySummaries();
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (!CanEditForm) return;
        if (!BeijingTime.TryParseDate(UnifiedDateText?.Trim(), out var bizDate))
        {
            CurrentStep = 0;
            await _dialogs.ShowWarningAsync("作业日期格式不正确", "请使用 YYYY-MM-DD 格式填写作业日期。");
            return;
        }

        for (var i = 0; i < Lines.Count; i++)
        {
            if (Lines[i].HasInvalidQuantity || Lines[i].Quantity is not > 0m)
            {
                CurrentStep = 2;
                await _dialogs.ShowWarningAsync("数量无效", $"请填写第 {i + 1} 行「{Lines[i].PrimaryDisplay}」的大于 0 的纯数字数量。");
                return;
            }
            if (Lines[i].HasInvalidPrice || Lines[i].Price < 0m)
            {
                CurrentStep = 2;
                await _dialogs.ShowWarningAsync("单价无效", $"第 {i + 1} 行「{Lines[i].PrimaryDisplay}」单价格式无效。");
                return;
            }
        }

        if (IsReceivableType && !TaxModes.IsExplicitDocumentMode(HeaderTaxMode))
        {
            CurrentStep = 0;
            await _dialogs.ShowWarningAsync("请明确选择本单计税方式", "该客户未设置明确默认计税或为混合计税，请在第一步选择「含税」或「未税」。");
            return;
        }

        var dateStr = bizDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var request = new FastOutboundRequest
        {
            Code = OrderCode?.Trim() ?? string.Empty,
            Type = OrderType,
            CustomerId = SelectedCustomer?.Id ?? string.Empty,
            OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
            DepartureTime = dateStr,
            PickingTime = dateStr,
            ReceiptTime = dateStr,
            TaxMode = TaxModes.IsExplicitDocumentMode(HeaderTaxMode) ? HeaderTaxMode : TaxModes.Included,
            Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
            Materials = Lines.Select(l => new FastOutboundMaterialRequest
            {
                MaterialId = l.MaterialId,
                Price = l.Price,
                Quantity = l.Quantity ?? 0m,
                TaxMode = l.TaxMode
            }).ToList()
        };

        var issue = OutboundWorkflowService.ValidateFastDepartureRequest(request);
        if (issue is not null)
        {
            await _dialogs.ShowWarningAsync("请检查签收单信息", issue.Message);
            return;
        }

        string? savePartnerDefault = null;
        if (NeedsExplicitTaxConfirm)
        {
            var incLines = Lines.Where(x => x.IsTaxIncluded).ToList();
            var excLines = Lines.Where(x => !x.IsTaxIncluded).ToList();
            var taxRes = await _dialogs.ShowTaxConfirmAsync(new LinuxTaxConfirmRequest(
                PartnerKindLabel: "客户",
                PartnerName: SelectedCustomer!.Name,
                PartnerDefaultTaxMode: PartnerDefaultTaxMode,
                HeaderTaxMode: request.TaxMode ?? TaxModes.Included,
                IncludedLineCount: incLines.Count,
                ExcludedLineCount: excLines.Count,
                IncludedAmount: incLines.Sum(x => x.Subtotal),
                ExcludedAmount: excLines.Sum(x => x.Subtotal),
                CanSavePartnerDefault: _canEditCustomer,
                ExtraWarning: UnpricedCount > 0 ? $"提醒：有 {UnpricedCount} 种货物单价为 0，将按 0 元提交。" : null,
                ConfirmButtonText: "确认极速签收"));
            if (!taxRes.Confirmed) return;
            savePartnerDefault = taxRes.SavePartnerDefaultMode;
        }
        else
        {
            var msg = $"单号：{request.Code}\n客户：{SelectedCustomer!.Name}\n类型：{request.Type}（{TaxModes.Label(request.TaxMode)}）\n" +
                      $"货物：{Lines.Count} 种 / 总数量 {TotalQuantity:0.###}\n总金额：¥{TotalAmount:0.00}（开票池 ¥{TaxableAmount:0.00}）\n\n" +
                      "提交后将直接完成签收并记入客户应收账款，确认提交吗？";
            if (!await _dialogs.ConfirmAsync("确认极速签收", msg, warning: true)) return;
        }

        IsBusy = true;
        HasError = false;
        try
        {
            if (Attachments.Count > 0)
            {
                var urls = new List<string>(Attachments.Count);
                for (var i = 0; i < Attachments.Count; i++)
                {
                    StatusMessage = $"正在上传回单照片 ({i + 1}/{Attachments.Count})……";
                    urls.Add(await _apiClient.UploadScopedImageAsync(Attachments[i].FullPath, ClientConstants.OutboundReceiptImageScope));
                }
                request.Annex = urls;
            }

            StatusMessage = "正在提交极速签收并执行防重在线回读复核……";
            // 严格走 OutboundWorkflowService.SubmitFastDepartureWithVerificationAsync：绝不自动重试，异常强制回读，未确认则锁定表单防重复记应收！
            var result = await _workflowService.SubmitFastDepartureWithVerificationAsync(request);
            switch (result.Outcome)
            {
                case FastDepartureOutcome.ConfirmedSuccess:
                case FastDepartureOutcome.RecoveredAfterUncertainResponse:
                    if (!string.IsNullOrWhiteSpace(savePartnerDefault) && SelectedCustomer is not null)
                    {
                        try
                        {
                            await _apiClient.SetCustomerDefaultTaxModeAsync(SelectedCustomer.Id, savePartnerDefault);
                            SelectedCustomer.DefaultTaxMode = savePartnerDefault;
                        }
                        catch { }
                    }
                    await _dialogs.ShowInfoAsync("极速签收成功", result.Message);
                    var doneCode = request.Code;
                    ResetCore();
                    _onSubmitted(doneCode);
                    break;

                case FastDepartureOutcome.RejectedByServer:
                    HasError = true;
                    StatusMessage = result.Message;
                    await _dialogs.ShowWarningAsync("未能提交", result.Message);
                    break;

                case FastDepartureOutcome.ConfirmedSuccessButVerifyFailed:
                case FastDepartureOutcome.UncertainLockRequired:
                    HasError = true;
                    IsLocked = true;
                    IsDirty = false;
                    StatusMessage = result.Message;
                    await _dialogs.ShowWarningAsync("请先回列表核对（表单已锁定防重）", result.Message);
                    _onNotify(result.Message, true);
                    break;
            }
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = $"提交中断：{ApiErrorFormatter.Format(ex)}";
            await _dialogs.ShowErrorAsync("提交中断", StatusMessage);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RenumberLines() { for (var i = 0; i < Lines.Count; i++) Lines[i].Index = i + 1; }

    private void NotifySummaries()
    {
        OnPropertyChanged(nameof(TotalQuantity));
        OnPropertyChanged(nameof(TotalAmount));
        OnPropertyChanged(nameof(TaxableAmount));
        OnPropertyChanged(nameof(UnpricedCount));
        OnPropertyChanged(nameof(NextToStep2Text));
        OnPropertyChanged(nameof(SummaryBanner));
    }

    private void MarkDirty() { if (!_suppressDirty) IsDirty = true; }

    public void Dispose()
    {
        MaterialSearch.Dispose();
        _frequentCts?.Cancel();
        _frequentCts?.Dispose();
    }
}
