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

namespace ZhengshiWMS.Linux.App.Modules.Partners;

public sealed class PartnerRowVm
{
    public PartnerKind Kind { get; }
    public string Id { get; }
    public string Code { get; }
    public string Name { get; }
    public string TypeText { get; }
    public string OperatingEntityName { get; }
    public string ManagerContactText { get; }
    public string DefaultTaxLabel { get; }
    public string ReconciledUntilText { get; }
    public string PrimaryBalanceText { get; }
    public string SecondaryBalanceText { get; }
    public string Status { get; }
    public bool ShowTaxAndReconciled { get; }

    public CustomerItem? RawCustomer { get; }
    public SupplierItem? RawSupplier { get; }
    public CarrierItem? RawCarrier { get; }

    public PartnerRowVm(CustomerItem c)
    {
        Kind = PartnerKind.Customer;
        RawCustomer = c;
        Id = c.Id;
        Code = string.IsNullOrWhiteSpace(c.Code) ? "—" : c.Code;
        Name = c.Name;
        TypeText = string.IsNullOrWhiteSpace(c.Type) ? "企业" : c.Type;
        OperatingEntityName = !string.IsNullOrWhiteSpace(c.OperatingEntityShortName) ? c.OperatingEntityShortName : (string.IsNullOrWhiteSpace(c.OperatingEntityName) ? "—" : c.OperatingEntityName);
        ManagerContactText = string.Join(" / ", new[] { c.Manager, c.Contact }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrEmpty(ManagerContactText)) ManagerContactText = "—";
        DefaultTaxLabel = TaxModes.PartnerLabel(c.DefaultTaxMode);
        ReconciledUntilText = c.ReconciledUntilDate > 0 ? BeijingTime.FormatDate(c.ReconciledUntilDate) : "未设置";
        PrimaryBalanceText = $"¥{OutboundDomainHelper.FormatMoney3(c.ReceivableBalance)}";
        SecondaryBalanceText = $"¥{OutboundDomainHelper.FormatMoney3(c.CreditBalance)}";
        Status = string.IsNullOrWhiteSpace(c.Status) ? CustomerStatuses.Active : c.Status;
        ShowTaxAndReconciled = true;
    }

    public PartnerRowVm(SupplierItem s)
    {
        Kind = PartnerKind.Supplier;
        RawSupplier = s;
        Id = s.Id;
        Code = string.IsNullOrWhiteSpace(s.Code) ? "—" : s.Code;
        Name = s.Name;
        TypeText = $"{(string.IsNullOrWhiteSpace(s.Type) ? "企业" : s.Type)} · L{(s.Level > 0 ? s.Level : 1)}";
        OperatingEntityName = !string.IsNullOrWhiteSpace(s.OperatingEntityShortName) ? s.OperatingEntityShortName : (string.IsNullOrWhiteSpace(s.OperatingEntityName) ? "—" : s.OperatingEntityName);
        ManagerContactText = string.Join(" / ", new[] { s.Manager, s.Contact }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrEmpty(ManagerContactText)) ManagerContactText = "—";
        DefaultTaxLabel = TaxModes.PartnerLabel(s.DefaultTaxMode);
        ReconciledUntilText = s.ReconciledUntilDate > 0 ? BeijingTime.FormatDate(s.ReconciledUntilDate) : "未设置";
        PrimaryBalanceText = $"¥{OutboundDomainHelper.FormatMoney3(s.PayableBalance)}";
        SecondaryBalanceText = $"¥{OutboundDomainHelper.FormatMoney3(s.PrepaidBalance)}";
        Status = string.IsNullOrWhiteSpace(s.Status) ? SupplierStatuses.Active : s.Status;
        ShowTaxAndReconciled = true;
    }

    public PartnerRowVm(CarrierItem car)
    {
        Kind = PartnerKind.Carrier;
        RawCarrier = car;
        Id = car.Id;
        Code = string.IsNullOrWhiteSpace(car.Code) ? "—" : car.Code;
        Name = car.Name;
        TypeText = string.IsNullOrWhiteSpace(car.Type) ? "企业" : car.Type;
        OperatingEntityName = !string.IsNullOrWhiteSpace(car.OperatingEntityShortName) ? car.OperatingEntityShortName : (string.IsNullOrWhiteSpace(car.OperatingEntityName) ? "—" : car.OperatingEntityName);
        ManagerContactText = string.Join(" / ", new[] { car.Manager, car.Contact }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrEmpty(ManagerContactText)) ManagerContactText = "—";
        DefaultTaxLabel = "—";
        ReconciledUntilText = "—";
        PrimaryBalanceText = $"¥{OutboundDomainHelper.FormatMoney3(car.PayableBalance)}";
        SecondaryBalanceText = $"¥{OutboundDomainHelper.FormatMoney3(car.PrepaidBalance)}";
        Status = string.IsNullOrWhiteSpace(car.Status) ? CarrierStatuses.Active : car.Status;
        ShowTaxAndReconciled = false;
    }
}

public abstract partial class PartnerListViewModelBase : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    protected readonly IWmsApiClient ApiClient;
    protected readonly UserSession Session;
    protected readonly ILinuxDialogService Dialogs;
    protected readonly Action<string, bool> OnNotify;

    private CancellationTokenSource? _loadCts;
    private bool _optionsLoaded;

    public PartnerKind Kind { get; }
    public ObservableCollection<PartnerRowVm> Items { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityOptions { get; } = [];
    public IReadOnlyList<TaxModeOption> TaxFilterOptions { get; } =
    [
        new("", "全部计税方式"),
        new(TaxModes.Included, "默认含税"),
        new(TaxModes.Excluded, "默认未税"),
        new(TaxModes.Mixed, "混合按单"),
        new(TaxModes.Unset, "未设置")
    ];

    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterCode = string.Empty;
    [ObservableProperty] private string _filterContact = string.Empty;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private TaxModeOption _selectedTaxFilter;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _summaryText = "正在加载往来单位列表……";

    public string KindLabel => Kind switch
    {
        PartnerKind.Customer => "客户",
        PartnerKind.Supplier => "供应商",
        _ => "承运商"
    };
    public string AddButtonText => $"+ 新增{KindLabel}";
    public string PrimaryBalanceHeader => Kind == PartnerKind.Customer ? "应收余额" : "应付余额";
    public string SecondaryBalanceHeader => Kind == PartnerKind.Customer ? "贷项余额" : "预付余额";
    public bool ShowTaxAndReconciled => Kind != PartnerKind.Carrier;
    public bool ShowRecountReceivables => Kind == PartnerKind.Customer && CanEdit;

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanChangeStatus { get; }
    public bool CanManageLedger { get; }

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 家{KindLabel} · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;
    public bool IsEmpty => !IsLoading && Items.Count == 0;

    protected PartnerListViewModelBase(
        PartnerKind kind,
        IWmsApiClient apiClient,
        UserSession session,
        ILinuxDialogService dialogs,
        Action<string, bool> onNotify)
    {
        Kind = kind;
        ApiClient = apiClient;
        Session = session;
        Dialogs = dialogs;
        OnNotify = onNotify;
        _selectedTaxFilter = TaxFilterOptions[0];

        var btns = session.Permissions.Buttons;
        switch (kind)
        {
            case PartnerKind.Customer:
                CanEdit = PermissionChecker.CanEditCustomer(btns);
                CanAdd = CanEdit;
                CanChangeStatus = PermissionChecker.CanChangeCustomerStatus(btns);
                CanManageLedger = CanEdit || PermissionChecker.CanViewCustomerList(btns);
                break;
            case PartnerKind.Supplier:
                CanEdit = PermissionChecker.CanEditSupplier(btns);
                CanAdd = CanEdit;
                CanChangeStatus = PermissionChecker.CanChangeSupplierStatus(btns);
                CanManageLedger = PermissionChecker.CanManageSupplierTransaction(btns);
                break;
            default:
                CanAdd = PermissionChecker.CanAddCarrier(btns) || PermissionChecker.CanEditCarrier(btns);
                CanEdit = PermissionChecker.CanEditCarrier(btns);
                CanChangeStatus = PermissionChecker.CanChangeCarrierStatus(btns);
                CanManageLedger = PermissionChecker.CanManageCarrierTransaction(btns);
                break;
        }
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_optionsLoaded)
        {
            _optionsLoaded = true;
            _ = LoadEntityOptionsAsync();
        }
        if (Items.Count == 0) await LoadAsync();
    }

    public Task RefreshPageAsync() => LoadAsync();

    private async Task LoadEntityOptionsAsync()
    {
        try
        {
            var ents = await ApiClient.GetOperatingEntityOptionsAsync("all");
            OperatingEntityOptions.Clear();
            OperatingEntityOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部经营主体", ShortName = "全部经营主体" });
            foreach (var e in ents) OperatingEntityOptions.Add(e);
            SelectedOperatingEntity = OperatingEntityOptions[0];
        }
        catch { }
    }

    [RelayCommand]
    private async Task QueryAsync()
    {
        CurrentPage = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        FilterName = string.Empty;
        FilterCode = string.Empty;
        FilterContact = string.Empty;
        SelectedOperatingEntity = OperatingEntityOptions.FirstOrDefault();
        SelectedTaxFilter = TaxFilterOptions[0];
        CurrentPage = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AddNewAsync()
    {
        if (!CanAdd) return;
        var saved = Kind switch
        {
            PartnerKind.Customer => await Dialogs.ShowCustomerEditDialogAsync(null),
            PartnerKind.Supplier => await Dialogs.ShowSupplierEditDialogAsync(null),
            _ => await Dialogs.ShowCarrierEditDialogAsync(null)
        };
        if (saved)
        {
            OnNotify($"已新增{KindLabel}档案", false);
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task EditRowAsync(PartnerRowVm? row)
    {
        if (row is null || !CanEdit) return;
        var saved = Kind switch
        {
            PartnerKind.Customer => await Dialogs.ShowCustomerEditDialogAsync(row.RawCustomer),
            PartnerKind.Supplier => await Dialogs.ShowSupplierEditDialogAsync(row.RawSupplier),
            _ => await Dialogs.ShowCarrierEditDialogAsync(row.RawCarrier)
        };
        if (saved)
        {
            OnNotify($"已更新{KindLabel}「{row.Name}」档案", false);
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task OpenLedgerAsync(PartnerRowVm? row)
    {
        if (row is null) return;
        var target = Kind switch
        {
            PartnerKind.Customer => new PartnerLedgerTarget(Kind, row.Id, row.Name, row.Code, row.RawCustomer?.ReceivableBalance ?? 0m, row.RawCustomer?.CreditBalance ?? 0m, CanManageLedger),
            PartnerKind.Supplier => new PartnerLedgerTarget(Kind, row.Id, row.Name, row.Code, row.RawSupplier?.PayableBalance ?? 0m, row.RawSupplier?.PrepaidBalance ?? 0m, CanManageLedger),
            _ => new PartnerLedgerTarget(Kind, row.Id, row.Name, row.Code, row.RawCarrier?.PayableBalance ?? 0m, row.RawCarrier?.PrepaidBalance ?? 0m, CanManageLedger)
        };
        if (await Dialogs.ShowPartnerLedgerDialogAsync(target))
        {
            OnNotify($"{KindLabel}「{row.Name}」往来资金流水已更新", false);
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task SetReconciledDateAsync(PartnerRowVm? row)
    {
        if (row is null || !CanEdit || !ShowTaxAndReconciled) return;
        var current = row.ReconciledUntilText == "未设置" ? string.Empty : row.ReconciledUntilText;
        var input = await Dialogs.PromptTextAsync(
            title: $"设置对账截止日 · {row.Name}",
            prompt: "请输入已核对截止自然日（格式 YYYY-MM-DD；留空点击确认则清空截止日）：",
            placeholder: "例如 2026-12-31",
            confirmButtonText: "保存截止日",
            required: false,
            initialValue: current);
        if (input is null) return;

        string? dateStr = null;
        if (!string.IsNullOrWhiteSpace(input))
        {
            if (!BeijingTime.TryParseDate(input.Trim(), out var parsed))
            {
                await Dialogs.ShowWarningAsync("日期格式无效", "请使用 YYYY-MM-DD 格式。");
                return;
            }
            dateStr = parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        try
        {
            if (Kind == PartnerKind.Customer) await ApiClient.SetCustomerReconciledDateAsync(row.Id, dateStr);
            else await ApiClient.SetSupplierReconciledDateAsync(row.Id, dateStr);
            OnNotify($"已更新「{row.Name}」对账截止日", false);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            await Dialogs.ShowErrorAsync("设置失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task ToggleStatusAsync(PartnerRowVm? row)
    {
        if (row is null || !CanChangeStatus) return;
        var activeStatus = Kind == PartnerKind.Carrier ? CarrierStatuses.Active : CustomerStatuses.Active;
        var inactiveStatus = Kind == PartnerKind.Carrier ? CarrierStatuses.Inactive : CustomerStatuses.Inactive;
        var next = string.Equals(row.Status, activeStatus, StringComparison.Ordinal) ? inactiveStatus : activeStatus;
        if (!await Dialogs.ConfirmAsync("变更状态", $"确定将{KindLabel}「{row.Name}」状态由「{row.Status}」变更为「{next}」吗？", warning: true))
            return;

        try
        {
            switch (Kind)
            {
                case PartnerKind.Customer: await ApiClient.UpdateCustomerStatusAsync(row.Id, next); break;
                case PartnerKind.Supplier: await ApiClient.UpdateSupplierStatusAsync(row.Id, next); break;
                default: await ApiClient.UpdateCarrierStatusAsync(row.Id, next); break;
            }
            OnNotify($"{KindLabel}「{row.Name}」已变更为「{next}」", false);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            await Dialogs.ShowErrorAsync("变更状态失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task RecountAllCustomerReceivablesAsync()
    {
        if (!ShowRecountReceivables) return;
        if (!await Dialogs.ConfirmAsync("重算全部客户应收", "将基于后端全部有效流水重新校核并汇总所有客户应收/贷项余额，确定执行吗？", warning: true))
            return;
        try
        {
            await ApiClient.RecountCustomerReceivablesAsync();
            OnNotify("全部客户应收余额已重算完成", false);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            await Dialogs.ShowErrorAsync("重算失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private Task PreviousPageAsync()
    {
        if (!CanPrevPage) return Task.CompletedTask;
        CurrentPage--;
        return LoadAsync();
    }

    [RelayCommand]
    private Task NextPageAsync()
    {
        if (!CanNextPage) return Task.CompletedTask;
        CurrentPage++;
        return LoadAsync();
    }

    protected async Task LoadAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsLoading = true;
        SummaryText = $"正在查询{KindLabel}列表……";

        var name = string.IsNullOrWhiteSpace(FilterName) ? null : FilterName.Trim();
        var code = string.IsNullOrWhiteSpace(FilterCode) ? null : FilterCode.Trim();
        var contact = string.IsNullOrWhiteSpace(FilterContact) ? null : FilterContact.Trim();
        var entityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id;
        var tax = ShowTaxAndReconciled && !string.IsNullOrWhiteSpace(SelectedTaxFilter?.Value) ? SelectedTaxFilter.Value : null;

        try
        {
            Items.Clear();
            switch (Kind)
            {
                case PartnerKind.Customer:
                {
                    var p = await ApiClient.GetCustomerPageAsync(new CustomerPageQuery
                    {
                        Page = CurrentPage, Size = 20, Name = name, Code = code, Contact = contact, OperatingEntityId = entityId, DefaultTaxMode = tax
                    }, ct);
                    if (ct.IsCancellationRequested) return;
                    TotalCount = p.Total;
                    foreach (var c in p.List ?? []) Items.Add(new PartnerRowVm(c));
                    break;
                }
                case PartnerKind.Supplier:
                {
                    var p = await ApiClient.GetSupplierPageAsync(new SupplierPageQuery
                    {
                        Page = CurrentPage, Size = 20, Name = name, Code = code, Contact = contact, OperatingEntityId = entityId, DefaultTaxMode = tax
                    }, ct);
                    if (ct.IsCancellationRequested) return;
                    TotalCount = p.Total;
                    foreach (var s in p.List ?? []) Items.Add(new PartnerRowVm(s));
                    break;
                }
                default:
                {
                    var p = await ApiClient.GetCarrierPageAsync(new CarrierPageQuery
                    {
                        Page = CurrentPage, Size = 20, Name = name, Code = code, Contact = contact, OperatingEntityId = entityId
                    }, ct);
                    if (ct.IsCancellationRequested) return;
                    TotalCount = p.Total;
                    foreach (var car in p.List ?? []) Items.Add(new PartnerRowVm(car));
                    break;
                }
            }
            SummaryText = Items.Count == 0 ? $"暂无符合条件的{KindLabel}。" : $"已加载 {Items.Count} 家（共 {TotalCount} 家{KindLabel}）";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            SummaryText = $"查询失败：{ApiErrorFormatter.Format(ex)}";
            OnNotify(SummaryText, true);
        }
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

    public void Dispose()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
    }
}

public sealed class CustomerListViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    : PartnerListViewModelBase(PartnerKind.Customer, apiClient, session, dialogs, onNotify);

public sealed class SupplierListViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    : PartnerListViewModelBase(PartnerKind.Supplier, apiClient, session, dialogs, onNotify);

public sealed class CarrierListViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    : PartnerListViewModelBase(PartnerKind.Carrier, apiClient, session, dialogs, onNotify);
