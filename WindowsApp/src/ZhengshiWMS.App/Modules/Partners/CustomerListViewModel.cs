using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Partners;

public sealed class CustomerRowVm
{
    public CustomerItem Raw { get; }
    public string Id => Raw.Id;
    public string Name => Raw.Name;
    public string Code => Raw.Code;
    public string Type => Raw.Type;
    public string SubMeta => $"{Raw.Code}  ·  {Raw.Type}";
    public string EntityDisplay => FinanceDomainHelper.FormatOperatingEntityDisplay(Raw.OperatingEntityShortName, Raw.OperatingEntityName);
    public string EntityFullName => string.IsNullOrWhiteSpace(Raw.OperatingEntityName) ? EntityDisplay : Raw.OperatingEntityName;
    public string TaxModeLabel => TaxModes.PartnerLabel(Raw.DefaultTaxMode);
    public string ReceivableText => FinanceDomainHelper.FormatMoney4(Raw.ReceivableBalance);
    public string CreditText => FinanceDomainHelper.FormatMoney4(Raw.CreditBalance);
    public bool HasCredit => Raw.CreditBalance > 0m;
    public string Status => Raw.Status;
    public string Manager => Raw.Manager;
    public string Contact => Raw.Contact;
    public string ManagerContact => FinanceDomainHelper.FormatManagerContact(Raw.Manager, Raw.Contact);
    public string ReconciledUntilText => Raw.ReconciledUntilDate > 0 ? BeijingTime.FormatDate(Raw.ReconciledUntilDate) : "—";
    public string Remark => Raw.Remark;
    public string LegalRepresentative => string.IsNullOrWhiteSpace(Raw.LegalRepresentative) ? "—" : Raw.LegalRepresentative;
    public string CreditIdentifier => string.IsNullOrWhiteSpace(Raw.UnifiedSocialCreditIdentifier) ? "—" : Raw.UnifiedSocialCreditIdentifier;
    public string Email => string.IsNullOrWhiteSpace(Raw.Email) ? "—" : Raw.Email;
    public string Address => string.IsNullOrWhiteSpace(Raw.Address) ? "—" : Raw.Address;
    public string CreateBy => string.IsNullOrWhiteSpace(Raw.CreateBy) ? "—" : Raw.CreateBy;
    public string CreatedAtText => BeijingTime.FormatDateTime(Raw.CreatedAt);
    public string UpdatedAtText => BeijingTime.FormatDateTime(Raw.UpdatedAt);
    public bool HasImage => !string.IsNullOrWhiteSpace(Raw.Image);

    public CustomerRowVm(CustomerItem raw) => Raw = raw;
}

public sealed partial class CustomerListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Func<string, IReadOnlyDictionary<string, object?>?, Task> _navigateAsync;
    private readonly Action<string, bool> _onNotify;
    private bool _initialized;
    private bool _optionsLoaded;

    public bool CanFilter { get; }
    public bool CanEdit { get; }
    public bool CanChangeStatus { get; }
    public bool CanDelete { get; }
    public bool CanJumpAcceptance { get; }
    public bool CanJumpInvoice { get; }
    public bool CanSetReconciledDate { get; }

    public ObservableCollection<CustomerRowVm> Rows { get; } = [];
    public ObservableCollection<OperatingEntityOption> EntityFilterOptions { get; } = [];

    public IReadOnlyList<TaxModeOption> TaxModeFilterOptions { get; } =
    [
        new(string.Empty, "全部计税"),
        new(TaxModes.Unset, "未设置"),
        new(TaxModes.Included, "默认含税"),
        new(TaxModes.Excluded, "默认未税"),
        new(TaxModes.Mixed, "混合按单")
    ];

    [ObservableProperty] private CustomerRowVm? _selectedRow;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterCode = string.Empty;
    [ObservableProperty] private string _filterOperatingEntityId = string.Empty;
    [ObservableProperty] private string _filterDefaultTaxMode = string.Empty;
    [ObservableProperty] private string _filterManager = string.Empty;
    [ObservableProperty] private string _filterContact = string.Empty;
    [ObservableProperty] private string _filterEmail = string.Empty;
    [ObservableProperty] private bool _isMoreFiltersOpen;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private int _page = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isRecounting;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string MoreFiltersButtonText => IsMoreFiltersOpen ? "收起更多筛选" : "更多筛选";
    public string UnsetFilterToggleText => string.Equals(FilterDefaultTaxMode, TaxModes.Unset, StringComparison.Ordinal) ? "查看全部客户" : "仅看未设含税";
    public bool HasSelectedRow => SelectedRow is not null;

    public CustomerListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Func<string, IReadOnlyDictionary<string, object?>?, Task> navigateAsync,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _navigateAsync = navigateAsync;
        _onNotify = onNotify;

        var buttons = session.Permissions.Buttons;
        CanFilter = PermissionChecker.CanViewCustomerList(buttons);
        CanEdit = PermissionChecker.CanEditCustomer(buttons);
        CanChangeStatus = PermissionChecker.CanChangeCustomerStatus(buttons);
        CanDelete = PermissionChecker.CanDeleteCustomer(buttons);
        CanJumpAcceptance = PermissionChecker.CanViewFinanceAcceptance(buttons);
        CanJumpInvoice = PermissionChecker.CanViewFinanceInvoice(buttons);
        CanSetReconciledDate = PermissionChecker.CanEditFinanceReconciliationOpening(buttons);
    }

    partial void OnIsMoreFiltersOpenChanged(bool value) => OnPropertyChanged(nameof(MoreFiltersButtonText));
    partial void OnFilterDefaultTaxModeChanged(string value) => OnPropertyChanged(nameof(UnsetFilterToggleText));
    partial void OnSelectedRowChanged(CustomerRowVm? value) => OnPropertyChanged(nameof(HasSelectedRow));

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_initialized)
        {
            _initialized = true;
            await LoadEntityOptionsAsync();
            await LoadPageAsync();
        }
    }

    public async Task RefreshPageAsync()
    {
        if (!_optionsLoaded) await LoadEntityOptionsAsync();
        await LoadPageAsync();
    }

    private async Task LoadEntityOptionsAsync()
    {
        try
        {
            var prev = FilterOperatingEntityId;
            var list = await _apiClient.GetOperatingEntityOptionsAsync("all");
            EntityFilterOptions.Clear();
            EntityFilterOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部我方主体" });
            foreach (var item in list)
            {
                EntityFilterOptions.Add(item);
            }
            if (!string.IsNullOrWhiteSpace(prev) && EntityFilterOptions.Any(e => string.Equals(e.Id, prev, StringComparison.Ordinal)))
            {
                FilterOperatingEntityId = prev;
            }
            _optionsLoaded = true;
        }
        catch
        {
            _optionsLoaded = false;
        }
    }

    [RelayCommand]
    private void ToggleMoreFilters() => IsMoreFiltersOpen = !IsMoreFiltersOpen;

    [RelayCommand]
    public async Task SearchAsync()
    {
        Page = 1;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task ToggleUnsetTaxFilterAsync()
    {
        FilterDefaultTaxMode = string.Equals(FilterDefaultTaxMode, TaxModes.Unset, StringComparison.Ordinal)
            ? string.Empty
            : TaxModes.Unset;
        Page = 1;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task ResetFiltersAsync()
    {
        FilterName = string.Empty;
        FilterCode = string.Empty;
        FilterOperatingEntityId = string.Empty;
        FilterDefaultTaxMode = string.Empty;
        FilterManager = string.Empty;
        FilterContact = string.Empty;
        FilterEmail = string.Empty;
        Page = 1;
        await LoadPageAsync();
    }

    [RelayCommand]
    public async Task LoadPageAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        ErrorMessage = string.Empty;
        var prevId = SelectedRow?.Id;
        try
        {
            var data = await _apiClient.GetCustomerPageAsync(new CustomerPageQuery
            {
                Page = Page,
                Size = PageSize,
                Name = FilterName,
                Code = FilterCode,
                DefaultTaxMode = FilterDefaultTaxMode,
                OperatingEntityId = FilterOperatingEntityId,
                Manager = FilterManager,
                Contact = FilterContact,
                Email = FilterEmail
            });
            TotalCount = data.Total;
            Rows.Clear();
            foreach (var item in data.List)
            {
                Rows.Add(new CustomerRowVm(item));
            }
            SelectedRow = (!string.IsNullOrWhiteSpace(prevId) ? Rows.FirstOrDefault(r => r.Id == prevId) : null)
                          ?? Rows.FirstOrDefault();
            _onNotify($"客户列表已更新：共 {TotalCount} 家客户", false);
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
            _onNotify($"加载客户列表失败：{ErrorMessage}", true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task AddCustomerAsync()
    {
        if (_dialogs.ShowPartnerEditorDialog(PartnerKind.Customer))
        {
            _onNotify("已新增客户档案", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task EditCustomerAsync(CustomerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanEdit) return;
        if (_dialogs.ShowPartnerEditorDialog(PartnerKind.Customer, editingCustomer: row.Raw))
        {
            _onNotify($"已更新客户「{row.Name}」档案", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task ChangeStatusAsync(CustomerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanChangeStatus) return;
        if (_dialogs.ShowPartnerStatusDialog(
            "变更客户状态",
            row.Name,
            row.Status,
            CustomerStatuses.Selectable,
            (newStatus, ct) => _apiClient.UpdateCustomerStatusAsync(row.Id, newStatus, ct)))
        {
            _onNotify($"已更新客户「{row.Name}」状态", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task DeleteCustomerAsync(CustomerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanDelete) return;
        if (!_dialogs.Confirm("删除客户", $"确定将客户「{row.Name}（{row.Code}）」标记删除吗？\r\n若存在未结清余额、流水、票据或单据引用，系统将拒绝删除。", warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.UpdateCustomerStatusAsync(row.Id, CustomerStatuses.Deleted);
            _onNotify($"已删除客户「{row.Name}」", false);
            await LoadPageAsync();
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task OpenTransactionsAsync(CustomerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null) return;
        var changed = _dialogs.ShowPartnerTransactionDialog(
            PartnerKind.Customer,
            row.Id,
            row.Name,
            row.Raw.ReceivableBalance,
            row.Raw.CreditBalance,
            canAddTransaction: true);
        if (changed)
        {
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task SetReconciledDateAsync(CustomerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanSetReconciledDate) return;
        if (_dialogs.ShowPartnerReconciledDateDialog(
            "客户",
            row.Name,
            row.Raw.ReconciledUntilDate,
            (dateYmd, ct) => _apiClient.SetCustomerReconciledDateAsync(row.Id, dateYmd, ct)))
        {
            _onNotify($"已更新客户「{row.Name}」已对账截至日期", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public async Task RecountReceivablesAsync()
    {
        if (IsRecounting) return;
        if (!_dialogs.Confirm(
            "全量重算应收账款",
            "全量重算将核对全部客户的出库应收与流水余额，耗时较长（最长约 2 分钟）且服务器开销较大，确认立即执行？",
            warning: true))
        {
            return;
        }

        IsRecounting = true;
        _onNotify("正在全量重算所有客户应收账款，请耐心等待（最长 120 秒）……", false);
        try
        {
            await _apiClient.RecountCustomerReceivablesAsync();
            _dialogs.ShowInfo("重算完成", "全部客户的出库应收与流水余额已重新统计校验完成。");
            _onNotify("全量重算客户应收账款完成", false);
            await LoadPageAsync();
        }
        catch (Exception ex)
        {
            var msg = ApiErrorFormatter.Format(ex);
            _dialogs.ShowError("全量重算失败", msg);
            _onNotify($"全量重算失败：{msg}", true);
        }
        finally
        {
            IsRecounting = false;
        }
    }

    [RelayCommand]
    private async Task JumpToAcceptanceAsync(CustomerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanJumpAcceptance) return;
        await _navigateAsync(RoutePaths.FinanceAcceptance, new Dictionary<string, object?>
        {
            ["customer_id"] = row.Id,
            ["customer_name"] = row.Name
        });
    }

    [RelayCommand]
    private async Task JumpToInvoiceAsync(CustomerRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanJumpInvoice) return;
        await _navigateAsync(RoutePaths.FinanceInvoice, new Dictionary<string, object?>
        {
            ["customer_id"] = row.Id,
            ["customer_name"] = row.Name
        });
    }

    [RelayCommand]
    private void PreviewSelectedLogo()
    {
        if (SelectedRow is not null && SelectedRow.HasImage)
        {
            _dialogs.ShowAttachments($"客户图片 · {SelectedRow.Name}", [SelectedRow.Raw.Image]);
        }
    }
}
