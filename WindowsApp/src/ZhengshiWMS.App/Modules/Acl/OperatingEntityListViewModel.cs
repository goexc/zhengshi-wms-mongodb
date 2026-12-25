using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public sealed record AclFilterOption(string Value, string Label);

public sealed class OperatingEntityRowVm
{
    public OperatingEntityRowVm(OperatingEntityItem item)
    {
        Item = item;
        IsActive = string.Equals(item.Status, OperatingEntityStatuses.Active, StringComparison.Ordinal);
        IsDefault = item.IsDefault;
        StatusLabel = string.IsNullOrWhiteSpace(item.StatusLabel) ? OperatingEntityStatuses.Label(item.Status) : item.StatusLabel;
        TaxpayerLabel = string.IsNullOrWhiteSpace(item.TaxpayerTypeLabel) ? TaxpayerTypes.Label(item.TaxpayerType) : item.TaxpayerTypeLabel;
        DisplayShortName = string.IsNullOrWhiteSpace(item.ShortName) ? item.Name : item.ShortName;
        BankSummary = string.IsNullOrWhiteSpace(item.BankName) && string.IsNullOrWhiteSpace(item.BankAccount)
            ? "—"
            : $"{item.BankName} {item.BankAccount}".Trim();
        CanSetAsDefault = !IsDefault && IsActive;
        CanToggleStatus = !(IsDefault && IsActive);
        CanDeleteRow = !IsDefault;
        ToggleStatusText = IsActive ? "停用" : "启用";
    }

    public OperatingEntityItem Item { get; }
    public string Id => Item.Id;
    public string Code => string.IsNullOrWhiteSpace(Item.Code) ? "—" : Item.Code;
    public string Name => Item.Name;
    public string DisplayShortName { get; }
    public bool IsDefault { get; }
    public bool IsActive { get; }
    public string StatusLabel { get; }
    public string TaxpayerLabel { get; }
    public string CreditCode => string.IsNullOrWhiteSpace(Item.UnifiedSocialCreditIdentifier) ? "—" : Item.UnifiedSocialCreditIdentifier;
    public string LegalRepresentative => string.IsNullOrWhiteSpace(Item.LegalRepresentative) ? "—" : Item.LegalRepresentative;
    public string Contact => string.IsNullOrWhiteSpace(Item.Contact) ? "—" : Item.Contact;
    public string BankSummary { get; }
    public long SortId => Item.SortId;
    public bool CanSetAsDefault { get; }
    public bool CanToggleStatus { get; }
    public bool CanDeleteRow { get; }
    public string ToggleStatusText { get; }
}

public sealed partial class OperatingEntityListViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly Action<string, bool> _notify;
    private bool _initialized;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private string _selectedStatus = string.Empty;
    [ObservableProperty] private string _selectedTaxpayerType = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private long _totalCount;

    public ObservableCollection<OperatingEntityRowVm> Items { get; } = [];

    public IReadOnlyList<AclFilterOption> StatusOptions { get; } =
    [
        new(string.Empty, "全部状态"),
        new(OperatingEntityStatuses.Active, "启用"),
        new(OperatingEntityStatuses.Disabled, "已停用")
    ];

    public IReadOnlyList<AclFilterOption> TaxpayerOptions { get; } =
    [
        new(string.Empty, "全部纳税人类型"),
        new(TaxpayerTypes.GeneralTaxpayer, "一般纳税人"),
        new(TaxpayerTypes.SmallScale, "小规模纳税人"),
        new(TaxpayerTypes.Individual, "个体工商户"),
        new(TaxpayerTypes.Other, "其他")
    ];

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanChangeStatus { get; }
    public bool CanSetDefault { get; }
    public bool CanDelete { get; }

    public OperatingEntityListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _notify = notify;

        var buttons = session.Permissions.Buttons;
        CanAdd = PermissionChecker.CanAddOperatingEntity(buttons);
        CanEdit = PermissionChecker.CanEditOperatingEntity(buttons);
        CanChangeStatus = PermissionChecker.CanChangeOperatingEntityStatus(buttons);
        CanSetDefault = PermissionChecker.CanSetDefaultOperatingEntity(buttons);
        CanDelete = PermissionChecker.CanDeleteOperatingEntity(buttons);
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_initialized)
        {
            _initialized = true;
            await LoadPageAsync(1);
        }
    }

    public Task RefreshPageAsync() => LoadPageAsync(CurrentPage);

    [RelayCommand]
    public Task QueryAsync() => LoadPageAsync(1);

    [RelayCommand]
    private async Task ResetAsync()
    {
        Keyword = string.Empty;
        SelectedStatus = string.Empty;
        SelectedTaxpayerType = string.Empty;
        await LoadPageAsync(1);
    }

    public async Task LoadPageAsync(int page)
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var safePage = Math.Max(1, page);
            var data = await _apiClient.GetOperatingEntitiesAsync(new OperatingEntityPageQuery
            {
                Page = safePage,
                Size = Math.Clamp(PageSize, 5, 100),
                Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim(),
                Status = string.IsNullOrWhiteSpace(SelectedStatus) ? null : SelectedStatus,
                TaxpayerType = string.IsNullOrWhiteSpace(SelectedTaxpayerType) ? null : SelectedTaxpayerType
            });

            CurrentPage = safePage;
            TotalCount = data.Total;
            Items.Clear();
            foreach (var item in data.List)
            {
                Items.Add(new OperatingEntityRowVm(item));
            }
            _notify($"经营主体已加载：共 {TotalCount} 条", false);
        }
        catch (Exception ex)
        {
            _notify($"加载经营主体失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (!CanAdd) return;
        if (_dialogs.ShowOperatingEntityEditorDialog(editingEntity: null))
        {
            await LoadPageAsync(1);
        }
    }

    [RelayCommand]
    private async Task EditAsync(OperatingEntityRowVm? row)
    {
        if (!CanEdit || row is null) return;
        if (_dialogs.ShowOperatingEntityEditorDialog(editingEntity: row.Item))
        {
            await LoadPageAsync(CurrentPage);
        }
    }

    [RelayCommand]
    private async Task SetDefaultAsync(OperatingEntityRowVm? row)
    {
        if (!CanSetDefault || row is null || !row.CanSetAsDefault) return;
        if (!_dialogs.Confirm("设为默认经营主体", $"确定将「{row.Name}」设为企业默认经营主体吗？\r\n设置后将自动取消原默认主体的默认标记。", warning: false))
        {
            return;
        }
        try
        {
            await _apiClient.SetDefaultOperatingEntityAsync(row.Id);
            _notify($"已将「{row.DisplayShortName}」设为默认经营主体", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("设置默认主体失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task ToggleStatusAsync(OperatingEntityRowVm? row)
    {
        if (!CanChangeStatus || row is null || !row.CanToggleStatus) return;
        var nextStatus = row.IsActive ? OperatingEntityStatuses.Disabled : OperatingEntityStatuses.Active;
        if (!_dialogs.Confirm($"{row.ToggleStatusText}经营主体", $"确定将「{row.Name}」状态切换为「{OperatingEntityStatuses.Label(nextStatus)}」吗？", warning: row.IsActive))
        {
            return;
        }
        try
        {
            await _apiClient.UpdateOperatingEntityStatusAsync(row.Id, nextStatus);
            _notify($"经营主体「{row.DisplayShortName}」已{row.ToggleStatusText}", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("变更状态失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(OperatingEntityRowVm? row)
    {
        if (!CanDelete || row is null || !row.CanDeleteRow) return;
        if (!_dialogs.Confirm(
            "删除经营主体",
            $"确定删除经营主体「{row.Name}」吗？\r\n若已被客户、供应商、承运商、出入库单或发票承兑引用，系统将拦截删除（建议改为停用）。",
            warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.RemoveOperatingEntityAsync(row.Id);
            _notify($"已删除经营主体「{row.DisplayShortName}」", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }
}
