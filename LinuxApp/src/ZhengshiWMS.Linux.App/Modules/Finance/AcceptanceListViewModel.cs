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

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public sealed record FilterChoice(string Value, string Label);

public sealed class AcceptanceRowVm
{
    public CustomerAcceptanceItem Raw { get; }
    public string BillNumber => Raw.BillNumber;
    public string CustomerName => string.IsNullOrWhiteSpace(Raw.CustomerName) ? "—" : Raw.CustomerName;
    public string EntityName => !string.IsNullOrWhiteSpace(Raw.OperatingEntityShortName) ? Raw.OperatingEntityShortName : (string.IsNullOrWhiteSpace(Raw.OperatingEntityName) ? "—" : Raw.OperatingEntityName);
    public string AmountText => $"¥{OutboundDomainHelper.FormatMoney3(Raw.Amount)}";
    public string ReceivedDateText => Raw.ReceivedDate > 0 ? BeijingTime.FormatDate(Raw.ReceivedDate) : "—";
    public string DueDateText => Raw.DueDate > 0 ? BeijingTime.FormatDate(Raw.DueDate) : "—";
    public string RedemptionDateText => Raw.RedemptionDate > 0 ? BeijingTime.FormatDate(Raw.RedemptionDate) : "—";
    public string Remark => Raw.Remark ?? string.Empty;
    public IReadOnlyList<string> AllAttachments { get; }
    public bool HasAnnex => AllAttachments.Count > 0;

    public bool IsPending => string.Equals(Raw.Status, FinanceDocumentStatuses.Pending, StringComparison.OrdinalIgnoreCase);
    public bool IsRedeemed => string.Equals(Raw.Status, FinanceDocumentStatuses.Redeemed, StringComparison.OrdinalIgnoreCase);
    public string StatusLabel => Raw.Status switch
    {
        FinanceDocumentStatuses.Pending => "待兑付",
        FinanceDocumentStatuses.Redeemed => "已兑付",
        FinanceDocumentStatuses.Voided => "已作废",
        _ => Raw.Status
    };

    public bool ShowEdit { get; }
    public bool ShowRedeem { get; }
    public bool ShowReverse { get; }
    public bool ShowVoid { get; }

    public AcceptanceRowVm(CustomerAcceptanceItem raw, bool canEdit, bool canRedeem, bool canReverse, bool canVoid)
    {
        Raw = raw;
        ShowEdit = canEdit && IsPending;
        ShowRedeem = canRedeem && IsPending;
        ShowReverse = canReverse && IsRedeemed;
        ShowVoid = canVoid && IsPending;
        AllAttachments = (raw.Annex ?? []).Concat(raw.RedemptionAnnex ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
    }
}

public sealed partial class AcceptanceListViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly Action<string, bool> _onNotify;
    private CancellationTokenSource? _loadCts;
    private bool _optionsLoaded;

    public ObservableCollection<AcceptanceRowVm> Items { get; } = [];
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];

    public IReadOnlyList<FilterChoice> StatusOptions { get; } =
    [
        new("", "全部状态"),
        new(FinanceDocumentStatuses.Pending, "待兑付"),
        new(FinanceDocumentStatuses.Redeemed, "已兑付"),
        new(FinanceDocumentStatuses.Voided, "已作废")
    ];
    public IReadOnlyList<FilterChoice> DueStateOptions { get; } =
    [
        new("", "全部到期状态"),
        new(FinanceDocumentStatuses.DueStateOverdue, "已逾期"),
        new(FinanceDocumentStatuses.DueStateSoon, "即将到期")
    ];

    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedEntity;
    [ObservableProperty] private FilterChoice _selectedStatus;
    [ObservableProperty] private FilterChoice _selectedDueState;
    [ObservableProperty] private string _dateStartText = string.Empty;
    [ObservableProperty] private string _dateEndText = string.Empty;

    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private CustomerAcceptanceSummary _summary = new();

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanRedeem { get; }
    public bool CanReverse { get; }
    public bool CanVoid { get; }

    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.Amount)}";
    public string PendingAmountText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.PendingAmount)}";
    public string RedeemedAmountText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.RedeemedAmount)}";
    public string OverdueAmountText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.OverdueAmount)}";
    public string VoidedAmountText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.VoidedAmount)}";

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 张承兑票据 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;
    public bool IsEmpty => !IsLoading && Items.Count == 0;

    public AcceptanceListViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _onNotify = onNotify;
        _selectedStatus = StatusOptions[0];
        _selectedDueState = DueStateOptions[0];

        var btns = session.Permissions.Buttons;
        CanAdd = PermissionChecker.CanAddFinanceAcceptance(btns);
        CanEdit = PermissionChecker.CanEditFinanceAcceptance(btns);
        CanRedeem = PermissionChecker.CanRedeemFinanceAcceptance(btns);
        CanReverse = PermissionChecker.CanReverseFinanceAcceptance(btns);
        CanVoid = PermissionChecker.CanVoidFinanceAcceptance(btns);
    }

    partial void OnSummaryChanged(CustomerAcceptanceSummary value)
    {
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(PendingAmountText));
        OnPropertyChanged(nameof(RedeemedAmountText));
        OnPropertyChanged(nameof(OverdueAmountText));
        OnPropertyChanged(nameof(VoidedAmountText));
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_optionsLoaded) { _optionsLoaded = true; _ = LoadOptionsAsync(); }
        if (Items.Count == 0) await LoadAsync();
    }

    public Task RefreshPageAsync() => LoadAsync();

    private async Task LoadOptionsAsync()
    {
        try
        {
            var cuss = await _apiClient.GetCustomersAsync();
            Customers.Clear();
            Customers.Add(new CustomerItem { Id = string.Empty, Name = "全部客户" });
            foreach (var c in cuss) Customers.Add(c);
            SelectedCustomer = Customers[0];
        }
        catch { }

        try
        {
            var ents = await _apiClient.GetOperatingEntityOptionsAsync("all");
            OperatingEntities.Clear();
            OperatingEntities.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部经营主体", ShortName = "全部经营主体" });
            foreach (var e in ents) OperatingEntities.Add(e);
            SelectedEntity = OperatingEntities[0];
        }
        catch { }
    }

    [RelayCommand] private async Task QueryAsync() { CurrentPage = 1; await LoadAsync(); }

    [RelayCommand]
    private async Task ResetAsync()
    {
        Keyword = string.Empty;
        SelectedCustomer = Customers.FirstOrDefault();
        SelectedEntity = OperatingEntities.FirstOrDefault();
        SelectedStatus = StatusOptions[0];
        SelectedDueState = DueStateOptions[0];
        DateStartText = string.Empty;
        DateEndText = string.Empty;
        CurrentPage = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AddNewAsync()
    {
        if (!CanAdd) return;
        if (await _dialogs.ShowAcceptanceEditDialogAsync(null))
        {
            _onNotify("客户承兑票据已登记", false);
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task EditRowAsync(AcceptanceRowVm? row)
    {
        if (row is null || !row.ShowEdit) return;
        if (await _dialogs.ShowAcceptanceEditDialogAsync(row.Raw))
        {
            _onNotify($"承兑票据 {row.BillNumber} 已更新", false);
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task RedeemRowAsync(AcceptanceRowVm? row)
    {
        if (row is null || !row.ShowRedeem) return;
        if (await _dialogs.ShowAcceptanceRedeemDialogAsync(row.Raw))
        {
            _onNotify($"承兑票据 {row.BillNumber} 已兑付核销", false);
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task ReverseRowAsync(AcceptanceRowVm? row)
    {
        if (row is null || !row.ShowReverse) return;
        var reason = await _dialogs.PromptTextAsync($"撤销兑付 · {row.BillNumber}", "请填写撤销兑付原因（将自动冲回对应回款流水并恢复为待兑付）：", "例如：银行退票/录入有误", "确认撤销兑付", required: true);
        if (string.IsNullOrWhiteSpace(reason)) return;

        try
        {
            await _apiClient.ReverseCustomerAcceptanceAsync(new CustomerDocumentVoidRequest
            {
                Id = row.Raw.Id,
                Version = row.Raw.Version,
                Reason = reason.Trim(),
                IdempotencyKey = Guid.NewGuid().ToString("N")
            });
            _onNotify($"承兑票据 {row.BillNumber} 已撤销兑付", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("撤销兑付失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private async Task VoidRowAsync(AcceptanceRowVm? row)
    {
        if (row is null || !row.ShowVoid) return;
        var reason = await _dialogs.PromptTextAsync($"作废承兑 · {row.BillNumber}", "请填写作废原因：", "例如：票据退回客户重开", "确认作废", required: true);
        if (string.IsNullOrWhiteSpace(reason)) return;

        try
        {
            await _apiClient.VoidCustomerAcceptanceAsync(new CustomerDocumentVoidRequest
            {
                Id = row.Raw.Id,
                Version = row.Raw.Version,
                Reason = reason.Trim(),
                IdempotencyKey = Guid.NewGuid().ToString("N")
            });
            _onNotify($"承兑票据 {row.BillNumber} 已作废", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("作废失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private Task PreviewAnnexAsync(AcceptanceRowVm? row)
        => row is null || !row.HasAnnex
            ? Task.CompletedTask
            : _dialogs.ShowAttachmentsAsync($"承兑凭证 · {row.BillNumber}", row.AllAttachments);

    [RelayCommand] private Task PrevPageAsync() { if (!CanPrevPage) return Task.CompletedTask; CurrentPage--; return LoadAsync(); }
    [RelayCommand] private Task NextPageAsync() { if (!CanNextPage) return Task.CompletedTask; CurrentPage++; return LoadAsync(); }

    private async Task LoadAsync()
    {
        string? startStr = null;
        string? endStr = null;
        if (!string.IsNullOrWhiteSpace(DateStartText))
        {
            if (!BeijingTime.TryParseDate(DateStartText.Trim(), out var d)) { await _dialogs.ShowWarningAsync("开始日期格式错误", "请使用 YYYY-MM-DD。"); return; }
            startStr = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        if (!string.IsNullOrWhiteSpace(DateEndText))
        {
            if (!BeijingTime.TryParseDate(DateEndText.Trim(), out var d)) { await _dialogs.ShowWarningAsync("结束日期格式错误", "请使用 YYYY-MM-DD。"); return; }
            endStr = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsLoading = true;
        try
        {
            var data = await _apiClient.GetCustomerAcceptancesAsync(new CustomerDocumentPageQuery
            {
                Page = CurrentPage,
                Size = 20,
                Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim(),
                CustomerId = string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? null : SelectedCustomer.Id,
                OperatingEntityId = string.IsNullOrWhiteSpace(SelectedEntity?.Id) ? null : SelectedEntity.Id,
                Status = string.IsNullOrWhiteSpace(SelectedStatus?.Value) ? null : SelectedStatus.Value,
                DueState = string.IsNullOrWhiteSpace(SelectedDueState?.Value) ? null : SelectedDueState.Value,
                DateStart = startStr,
                DateEnd = endStr
            }, ct);
            if (ct.IsCancellationRequested) return;

            Items.Clear();
            foreach (var it in data.List ?? []) Items.Add(new AcceptanceRowVm(it, CanEdit, CanRedeem, CanReverse, CanVoid));
            TotalCount = data.Total;
            Summary = data.Summary ?? new CustomerAcceptanceSummary();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _onNotify($"加载承兑失败：{ApiErrorFormatter.Format(ex)}", true); }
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

    public void Dispose() { _loadCts?.Cancel(); _loadCts?.Dispose(); }
}
