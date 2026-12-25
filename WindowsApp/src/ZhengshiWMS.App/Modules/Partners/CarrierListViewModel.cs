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

public sealed class CarrierRowVm
{
    public CarrierItem Raw { get; }
    public string Id => Raw.Id;
    public string Name => Raw.Name;
    public string Code => Raw.Code;
    public string Type => Raw.Type;
    public string SubMeta => $"{Raw.Code}  ·  {Raw.Type}";
    public string EntityDisplay => FinanceDomainHelper.FormatOperatingEntityDisplay(Raw.OperatingEntityShortName, Raw.OperatingEntityName);
    public string EntityFullName => string.IsNullOrWhiteSpace(Raw.OperatingEntityName) ? EntityDisplay : Raw.OperatingEntityName;
    public string PayableText => FinanceDomainHelper.FormatMoney4(Raw.PayableBalance);
    public string PrepaidText => FinanceDomainHelper.FormatMoney4(Raw.PrepaidBalance);
    public bool HasPrepaid => Raw.PrepaidBalance > 0m;
    public string Status => Raw.Status;
    public string ManagerContact => FinanceDomainHelper.FormatManagerContact(Raw.Manager, Raw.Contact);
    public string Remark => Raw.Remark;
    public string LegalRepresentative => string.IsNullOrWhiteSpace(Raw.LegalRepresentative) ? "—" : Raw.LegalRepresentative;
    public string CreditIdentifier => string.IsNullOrWhiteSpace(Raw.UnifiedSocialCreditIdentifier) ? "—" : Raw.UnifiedSocialCreditIdentifier;
    public string Email => string.IsNullOrWhiteSpace(Raw.Email) ? "—" : Raw.Email;
    public string Address => string.IsNullOrWhiteSpace(Raw.Address) ? "—" : Raw.Address;
    public string CreateBy => string.IsNullOrWhiteSpace(Raw.CreateBy) ? "—" : Raw.CreateBy;
    public string CreatedAtText => BeijingTime.FormatDateTime(Raw.CreatedAt);
    public string UpdatedAtText => BeijingTime.FormatDateTime(Raw.UpdatedAt);
    public bool HasImage => !string.IsNullOrWhiteSpace(Raw.Image);

    public CarrierRowVm(CarrierItem raw) => Raw = raw;
}

public sealed partial class CarrierListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private bool _initialized;
    private bool _optionsLoaded;

    public bool CanFilter { get; }
    public bool CanAdd { get; }
    public bool CanTransaction { get; }
    public bool CanChangeStatus { get; }
    public bool CanEdit { get; }
    public bool CanDelete { get; }

    public ObservableCollection<CarrierRowVm> Rows { get; } = [];
    public ObservableCollection<OperatingEntityOption> EntityFilterOptions { get; } = [];

    [ObservableProperty] private CarrierRowVm? _selectedRow;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private string _filterCode = string.Empty;
    [ObservableProperty] private string _filterOperatingEntityId = string.Empty;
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
    public bool HasSelectedRow => SelectedRow is not null;

    public CarrierListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;

        var buttons = session.Permissions.Buttons;
        CanFilter = PermissionChecker.CanViewCarrierList(buttons);
        CanAdd = PermissionChecker.CanAddCarrier(buttons);
        CanTransaction = PermissionChecker.CanManageCarrierTransaction(buttons);
        CanChangeStatus = PermissionChecker.CanChangeCarrierStatus(buttons);
        CanEdit = PermissionChecker.CanEditCarrier(buttons);
        CanDelete = PermissionChecker.CanDeleteCarrier(buttons);
    }

    partial void OnIsMoreFiltersOpenChanged(bool value) => OnPropertyChanged(nameof(MoreFiltersButtonText));
    partial void OnSelectedRowChanged(CarrierRowVm? value) => OnPropertyChanged(nameof(HasSelectedRow));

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
    private async Task ResetFiltersAsync()
    {
        FilterName = string.Empty;
        FilterCode = string.Empty;
        FilterOperatingEntityId = string.Empty;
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
            var data = await _apiClient.GetCarrierPageAsync(new CarrierPageQuery
            {
                Page = Page,
                Size = PageSize,
                Name = FilterName,
                Code = FilterCode,
                OperatingEntityId = FilterOperatingEntityId,
                Manager = FilterManager,
                Contact = FilterContact,
                Email = FilterEmail
            });
            TotalCount = data.Total;
            Rows.Clear();
            foreach (var item in data.List)
            {
                Rows.Add(new CarrierRowVm(item));
            }
            SelectedRow = (!string.IsNullOrWhiteSpace(prevId) ? Rows.FirstOrDefault(r => r.Id == prevId) : null)
                          ?? Rows.FirstOrDefault();
            _onNotify($"承运商列表已更新：共 {TotalCount} 家承运商", false);
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
            _onNotify($"加载承运商列表失败：{ErrorMessage}", true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task AddCarrierAsync()
    {
        if (!CanAdd) return;
        if (_dialogs.ShowPartnerEditorDialog(PartnerKind.Carrier))
        {
            _onNotify("已新增承运商档案", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task EditCarrierAsync(CarrierRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanEdit) return;
        if (_dialogs.ShowPartnerEditorDialog(PartnerKind.Carrier, editingCarrier: row.Raw))
        {
            _onNotify($"已更新承运商「{row.Name}」档案", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task ChangeStatusAsync(CarrierRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanChangeStatus) return;
        if (_dialogs.ShowPartnerStatusDialog(
            "变更承运商状态",
            row.Name,
            row.Status,
            CarrierStatuses.Selectable,
            (newStatus, ct) => _apiClient.UpdateCarrierStatusAsync(row.Id, newStatus, ct)))
        {
            _onNotify($"已更新承运商「{row.Name}」状态", false);
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task DeleteCarrierAsync(CarrierRowVm? row)
    {
        row ??= SelectedRow;
        if (row is null || !CanDelete) return;
        if (!_dialogs.Confirm("删除承运商", $"确定将承运商「{row.Name}（{row.Code}）」标记删除吗？\r\n若存在未结清余额、运费流水或单据引用，系统将拒绝删除。", warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.UpdateCarrierStatusAsync(row.Id, CarrierStatuses.Deleted);
            _onNotify($"已删除承运商「{row.Name}」", false);
            await LoadPageAsync();
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task OpenTransactionsAsync(CarrierRowVm? row)
        => await OpenTransactionsWithPresetAsync(row, null);

    [RelayCommand]
    private async Task OpenAddFreightAsync(CarrierRowVm? row)
        => await OpenTransactionsWithPresetAsync(row, "increase");

    [RelayCommand]
    private async Task OpenAddPaymentAsync(CarrierRowVm? row)
        => await OpenTransactionsWithPresetAsync(row, "payment");

    private async Task OpenTransactionsWithPresetAsync(CarrierRowVm? row, string? preset)
    {
        row ??= SelectedRow;
        if (row is null || !CanTransaction) return;
        var changed = _dialogs.ShowPartnerTransactionDialog(
            PartnerKind.Carrier,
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
    private void PreviewSelectedLogo()
    {
        if (SelectedRow is not null && SelectedRow.HasImage)
        {
            _dialogs.ShowAttachments($"承运商图片 · {SelectedRow.Name}", [SelectedRow.Raw.Image]);
        }
    }
}
