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

public sealed class SupplierRowVm
{
    public SupplierItem Raw { get; }
    public string Id => Raw.Id;
    public string Name => Raw.Name;
    public string Code => Raw.Code;
    public string Type => Raw.Type;
    public string LevelLabel => FinanceDomainHelper.SupplierLevelLabel(Raw.Level);
    public string SubMeta => $"{Raw.Code}  ·  {LevelLabel}  ·  {Raw.Type}";
    public string EntityDisplay => FinanceDomainHelper.FormatOperatingEntityDisplay(Raw.OperatingEntityShortName, Raw.OperatingEntityName);
    public string EntityFullName => string.IsNullOrWhiteSpace(Raw.OperatingEntityName) ? EntityDisplay : Raw.OperatingEntityName;
    public string TaxModeLabel => TaxModes.PartnerLabel(Raw.DefaultTaxMode);
    public string PayableText => FinanceDomainHelper.FormatMoney4(Raw.PayableBalance);
    public string PrepaidText => FinanceDomainHelper.FormatMoney4(Raw.PrepaidBalance);
    public bool HasPrepaid => Raw.PrepaidBalance > 0m;
    public string Status => Raw.Status;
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

    public SupplierRowVm(SupplierItem raw) => Raw = raw;
}

public sealed partial class SupplierListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private bool _initialized;
    private bool _optionsLoaded;

    public bool CanFilter { get; }
    public bool CanTransaction { get; }
    public bool CanChangeStatus { get; }
    public bool CanEdit { get; }
    public bool CanDelete { get; }
    public bool CanSetReconciledDate { get; }

    public IReadOnlyList<SupplierLevelOption> LevelFilterOptions { get; } =
    [
        new(0, "全部等级"),
        new(1, "一级供应商"),
        new(2, "二级供应商"),
        new(3, "三级供应商")
    ];

    public IReadOnlyList<TaxModeOption> TaxModeFilterOptions { get; } =
    [
        new(string.Empty, "全部计税"),
        new(TaxModes.Unset, "未设置"),
        new(TaxModes.Included, "默认含税"),
        new(TaxModes.Excluded, "默认未税"),
        new(TaxModes.Mixed, "混合按单")
    ];

    public ObservableCollection<SupplierRowVm> Rows { get; } = [];
    public ObservableCollection<OperatingEntityOption> EntityFilterOptions { get; } = [];

    [ObservableProperty] private SupplierRowVm? _selectedRow;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterCode = string.Empty;
    [ObservableProperty] private int _filterLevel;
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
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string MoreFiltersButtonText => IsMoreFiltersOpen ? "收起更多筛选" : "更多筛选";
    public string UnsetFilterToggleText => string.Equals(FilterDefaultTaxMode, TaxModes.Unset, StringComparison.Ordinal) ? "查看全部供应商" : "仅看未设含税";
    public bool HasSelectedRow => SelectedRow is not null;

    public SupplierListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;

        var buttons = session.Permissions.Buttons;
        CanFilter = PermissionChecker.CanViewSupplierList(buttons);
        CanTransaction = PermissionChecker.CanManageSupplierTransaction(buttons);
        CanChangeStatus = PermissionChecker.CanChangeSupplierStatus(buttons);
        CanEdit = PermissionChecker.CanEditSupplier(buttons);
        CanDelete = PermissionChecker.CanDeleteSupplier(buttons);
        CanSetReconciledDate = PermissionChecker.CanEditFinanceReconciliationOpening(buttons);
    }

    partial void OnIsMoreFiltersOpenChanged(bool value) => OnPropertyChanged(nameof(MoreFiltersButtonText));
    partial void OnFilterDefaultTaxModeChanged(string value) => OnPropertyChanged(nameof(UnsetFilterToggleText));
    partial void OnSelectedRowChanged(SupplierRowVm? value) => OnPropertyChanged(nameof(HasSelectedRow));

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
        FilterLevel = 0;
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
            var data = await _apiClient.GetSupplierPageAsync(new SupplierPageQuery
            {
                Page = Page,
                Size = PageSize,
                Name = FilterName,
                Code = FilterCode,
                Level = FilterLevel > 0 ? FilterLevel : null,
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
                Rows.Add(new SupplierRowVm(item));
            }
            SelectedRow = (!string.IsNullOrWhiteSpace(prevId) ? Rows.FirstOrDefault(r => r.Id == prevId) : null)
                          ?? Rows.FirstOrDefault();
            _onNotify($"供应商列表已更新：共 {TotalCount} 家供应商", false);
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
            _onNotify($"加载供应商列表失败：{ErrorMessage}", true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task AddSupplierAsync()
    {
        if (_dialogs.ShowPartnerEditorDialog(PartnerKind.Supplier))
        {
            _onNotify("已新增供应商档案", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task EditSupplierAsync(SupplierRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanEdit) return;
        if (_dialogs.ShowPartnerEditorDialog(PartnerKind.Supplier, editingSupplier: row.Raw))
        {
            _onNotify($"已更新供应商「{row.Name}」档案", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task ChangeStatusAsync(SupplierRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanChangeStatus) return;
        if (_dialogs.ShowPartnerStatusDialog(
            "变更供应商状态",
            row.Name,
            row.Status,
            SupplierStatuses.Selectable,
            (newStatus, ct) => _apiClient.UpdateSupplierStatusAsync(row.Id, newStatus, ct)))
        {
            _onNotify($"已更新供应商「{row.Name}」状态", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task DeleteSupplierAsync(SupplierRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanDelete) return;
        if (!_dialogs.Confirm("删除供应商", $"确定将供应商「{row.Name}（{row.Code}）」标记删除吗？\r\n若存在未结清余额、流水、发票或单据引用，系统将拒绝删除。", warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.UpdateSupplierStatusAsync(row.Id, SupplierStatuses.Deleted);
            _onNotify($"已删除供应商「{row.Name}」", false);
            await LoadPageAsync();
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task OpenTransactionsAsync(SupplierRowVm? row)
        => await OpenTransactionsWithPresetAsync(row, null);

    [RelayCommand]
    private async Task OpenAddPayableAsync(SupplierRowVm? row)
        => await OpenTransactionsWithPresetAsync(row, "increase");

    [RelayCommand]
    private async Task OpenAddPaymentAsync(SupplierRowVm? row)
        => await OpenTransactionsWithPresetAsync(row, "payment");

    private async Task OpenTransactionsWithPresetAsync(SupplierRowVm? row, string? preset)
    {
        row ??= SelectedRow;
        if (row is null || !CanTransaction) return;
        var changed = _dialogs.ShowPartnerTransactionDialog(
            PartnerKind.Supplier,
            row.Id,
            row.Name,
            row.Raw.PayableBalance,
            row.Raw.PrepaidBalance,
            canAddTransaction: CanTransaction,
            initialPreset: preset);
        if (changed)
        {
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task SetReconciledDateAsync(SupplierRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanSetReconciledDate) return;
        if (_dialogs.ShowPartnerReconciledDateDialog(
            "供应商",
            row.Name,
            row.Raw.ReconciledUntilDate,
            (dateYmd, ct) => _apiClient.SetSupplierReconciledDateAsync(row.Id, dateYmd, ct)))
        {
            _onNotify($"已更新供应商「{row.Name}」已对账截至日期", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private void PreviewSelectedLogo()
    {
        if (SelectedRow is not null && SelectedRow.HasImage)
        {
            _dialogs.ShowAttachments($"供应商图片 · {SelectedRow.Name}", [SelectedRow.Raw.Image]);
        }
    }
}
