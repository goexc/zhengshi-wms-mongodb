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

public sealed class InvoiceRowVm
{
    public string Id { get; }
    public long Version { get; }
    public string InvoiceNumber { get; }
    public string PartnerName { get; }
    public string EntityName { get; }
    public string DateText { get; }
    public string TaxRateText { get; }
    public string ExclTaxText { get; }
    public string TaxAmountText { get; }
    public string TotalAmountText { get; }
    public string StatusLabel { get; }
    public string Remark { get; }
    public IReadOnlyList<string> Annex { get; }
    public bool HasAnnex => Annex.Count > 0;
    public bool ShowEdit { get; }
    public bool ShowVoid { get; }
    public CustomerInvoiceItem? RawCustomerInvoice { get; }
    public SupplierInvoiceItem? RawSupplierInvoice { get; }

    public InvoiceRowVm(CustomerInvoiceItem raw, bool canEdit, bool canVoid)
    {
        RawCustomerInvoice = raw;
        Id = raw.Id;
        Version = raw.Version;
        InvoiceNumber = raw.InvoiceNumber;
        PartnerName = string.IsNullOrWhiteSpace(raw.CustomerName) ? "—" : raw.CustomerName;
        EntityName = !string.IsNullOrWhiteSpace(raw.OperatingEntityShortName) ? raw.OperatingEntityShortName : (string.IsNullOrWhiteSpace(raw.OperatingEntityName) ? "—" : raw.OperatingEntityName);
        DateText = raw.InvoiceDate > 0 ? BeijingTime.FormatDate(raw.InvoiceDate) : "—";
        TaxRateText = $"{raw.TaxRate:0.##}%";
        ExclTaxText = $"¥{OutboundDomainHelper.FormatMoney3(raw.AmountExcludingTax)}";
        TaxAmountText = $"¥{OutboundDomainHelper.FormatMoney3(raw.TaxAmount)}";
        TotalAmountText = $"¥{OutboundDomainHelper.FormatMoney3(raw.TotalAmount)}";
        var isActive = string.Equals(raw.Status, FinanceDocumentStatuses.Active, StringComparison.OrdinalIgnoreCase);
        StatusLabel = isActive ? "有效" : "已作废";
        Remark = raw.Remark ?? string.Empty;
        Annex = (raw.Annex ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        ShowEdit = canEdit && isActive;
        ShowVoid = canVoid && isActive;
    }

    public InvoiceRowVm(SupplierInvoiceItem raw, bool canEdit, bool canVoid)
    {
        RawSupplierInvoice = raw;
        Id = raw.Id;
        Version = raw.Version;
        InvoiceNumber = raw.InvoiceNumber;
        PartnerName = string.IsNullOrWhiteSpace(raw.SupplierName) ? "—" : raw.SupplierName;
        EntityName = !string.IsNullOrWhiteSpace(raw.OperatingEntityShortName) ? raw.OperatingEntityShortName : (string.IsNullOrWhiteSpace(raw.OperatingEntityName) ? "—" : raw.OperatingEntityName);
        DateText = raw.InvoiceDate > 0 ? BeijingTime.FormatDate(raw.InvoiceDate) : "—";
        TaxRateText = $"{raw.TaxRate:0.##}%";
        ExclTaxText = $"¥{OutboundDomainHelper.FormatMoney3(raw.AmountExcludingTax)}";
        TaxAmountText = $"¥{OutboundDomainHelper.FormatMoney3(raw.TaxAmount)}";
        TotalAmountText = $"¥{OutboundDomainHelper.FormatMoney3(raw.TotalAmount)}";
        var isActive = string.Equals(raw.Status, FinanceDocumentStatuses.Active, StringComparison.OrdinalIgnoreCase);
        StatusLabel = isActive ? "有效" : "已作废";
        Remark = raw.Remark ?? string.Empty;
        Annex = (raw.Annex ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        ShowEdit = canEdit && isActive;
        ShowVoid = canVoid && isActive;
    }
}

public abstract partial class InvoiceListViewModelBase : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    protected readonly IWmsApiClient ApiClient;
    protected readonly ILinuxDialogService Dialogs;
    protected readonly Action<string, bool> OnNotify;
    private CancellationTokenSource? _loadCts;
    private bool _optionsLoaded;

    public bool IsSupplier { get; }
    public bool IsCustomer => !IsSupplier;
    public ObservableCollection<InvoiceRowVm> Items { get; } = [];
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<SupplierItem> Suppliers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];

    public IReadOnlyList<FilterChoice> StatusOptions { get; } =
    [
        new("", "全部状态"),
        new(FinanceDocumentStatuses.Active, "有效"),
        new(FinanceDocumentStatuses.Voided, "已作废")
    ];
    public IReadOnlyList<FilterChoice> TaxRateOptions { get; } =
    [
        new("", "全部税率"),
        new("13", "13%"), new("9", "9%"), new("6", "6%"), new("3", "3%"), new("1", "1%"), new("0", "0%")
    ];

    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private OperatingEntityOption? _selectedEntity;
    [ObservableProperty] private FilterChoice _selectedStatus;
    [ObservableProperty] private FilterChoice _selectedTaxRate;
    [ObservableProperty] private string _dateStartText = string.Empty;
    [ObservableProperty] private string _dateEndText = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private CustomerInvoiceSummary _summary = new();

    public bool CanAdd { get; }
    public bool CanEdit { get; }
    public bool CanVoid { get; }

    public string KindLabel => IsSupplier ? "进项发票" : "销项发票";
    public string PartnerColumnHeader => IsSupplier ? "供应商" : "客户";
    public string AddButtonText => $"+ 登记{KindLabel}";
    public string ExclTotalText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.AmountExcludingTax)}";
    public string TaxTotalText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.TaxAmount)}";
    public string GrandTotalText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.TotalAmount)}";
    public string VoidedTotalText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.VoidedAmount)}";

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 张{KindLabel} · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;
    public bool IsEmpty => !IsLoading && Items.Count == 0;

    protected InvoiceListViewModelBase(bool isSupplier, IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    {
        IsSupplier = isSupplier;
        ApiClient = apiClient;
        Dialogs = dialogs;
        OnNotify = onNotify;
        _selectedStatus = StatusOptions[0];
        _selectedTaxRate = TaxRateOptions[0];

        var btns = session.Permissions.Buttons;
        CanAdd = isSupplier ? PermissionChecker.CanAddSupplierInvoice(btns) : PermissionChecker.CanAddFinanceInvoice(btns);
        CanEdit = isSupplier ? PermissionChecker.CanEditSupplierInvoice(btns) : PermissionChecker.CanEditFinanceInvoice(btns);
        CanVoid = isSupplier ? PermissionChecker.CanVoidSupplierInvoice(btns) : PermissionChecker.CanVoidFinanceInvoice(btns);
    }

    partial void OnSummaryChanged(CustomerInvoiceSummary value)
    {
        OnPropertyChanged(nameof(ExclTotalText));
        OnPropertyChanged(nameof(TaxTotalText));
        OnPropertyChanged(nameof(GrandTotalText));
        OnPropertyChanged(nameof(VoidedTotalText));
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
            if (IsSupplier)
            {
                var sups = await ApiClient.GetSuppliersAsync();
                Suppliers.Clear();
                Suppliers.Add(new SupplierItem { Id = string.Empty, Name = "全部供应商" });
                foreach (var s in sups) Suppliers.Add(s);
                SelectedSupplier = Suppliers[0];
            }
            else
            {
                var cuss = await ApiClient.GetCustomersAsync();
                Customers.Clear();
                Customers.Add(new CustomerItem { Id = string.Empty, Name = "全部客户" });
                foreach (var c in cuss) Customers.Add(c);
                SelectedCustomer = Customers[0];
            }
        }
        catch { }

        try
        {
            var ents = await ApiClient.GetOperatingEntityOptionsAsync("all");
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
        SelectedSupplier = Suppliers.FirstOrDefault();
        SelectedEntity = OperatingEntities.FirstOrDefault();
        SelectedStatus = StatusOptions[0];
        SelectedTaxRate = TaxRateOptions[0];
        DateStartText = string.Empty;
        DateEndText = string.Empty;
        CurrentPage = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task AddNewAsync()
    {
        if (!CanAdd) return;
        var saved = IsSupplier
            ? await Dialogs.ShowSupplierInvoiceEditDialogAsync(null)
            : await Dialogs.ShowCustomerInvoiceEditDialogAsync(null);
        if (saved) { OnNotify($"已登记{KindLabel}", false); await LoadAsync(); }
    }

    [RelayCommand]
    private async Task EditRowAsync(InvoiceRowVm? row)
    {
        if (row is null || !row.ShowEdit) return;
        var saved = IsSupplier
            ? await Dialogs.ShowSupplierInvoiceEditDialogAsync(row.RawSupplierInvoice)
            : await Dialogs.ShowCustomerInvoiceEditDialogAsync(row.RawCustomerInvoice);
        if (saved) { OnNotify($"{KindLabel} {row.InvoiceNumber} 已更新", false); await LoadAsync(); }
    }

    [RelayCommand]
    private async Task VoidRowAsync(InvoiceRowVm? row)
    {
        if (row is null || !row.ShowVoid) return;
        var reason = await Dialogs.PromptTextAsync($"作废{KindLabel} · {row.InvoiceNumber}", "请填写作废原因：", "例如：票面信息有误已红冲重开", "确认作废", required: true);
        if (string.IsNullOrWhiteSpace(reason)) return;

        try
        {
            var req = new CustomerDocumentVoidRequest
            {
                Id = row.Id,
                Version = row.Version,
                Reason = reason.Trim(),
                IdempotencyKey = Guid.NewGuid().ToString("N")
            };
            if (IsSupplier) await ApiClient.VoidSupplierInvoiceAsync(req);
            else await ApiClient.VoidCustomerInvoiceAsync(req);
            OnNotify($"{KindLabel} {row.InvoiceNumber} 已作废", false);
            await LoadAsync();
        }
        catch (Exception ex) { await Dialogs.ShowErrorAsync("作废失败", ApiErrorFormatter.Format(ex)); }
    }

    [RelayCommand]
    private Task PreviewAnnexAsync(InvoiceRowVm? row)
        => row is null || !row.HasAnnex ? Task.CompletedTask : Dialogs.ShowAttachmentsAsync($"{KindLabel}凭证 · {row.InvoiceNumber}", row.Annex);

    [RelayCommand] private Task PrevPageAsync() { if (!CanPrevPage) return Task.CompletedTask; CurrentPage--; return LoadAsync(); }
    [RelayCommand] private Task NextPageAsync() { if (!CanNextPage) return Task.CompletedTask; CurrentPage++; return LoadAsync(); }

    private async Task LoadAsync()
    {
        string? startStr = null;
        string? endStr = null;
        if (!string.IsNullOrWhiteSpace(DateStartText))
        {
            if (!BeijingTime.TryParseDate(DateStartText.Trim(), out var d)) { await Dialogs.ShowWarningAsync("开始日期格式错误", "请使用 YYYY-MM-DD。"); return; }
            startStr = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        if (!string.IsNullOrWhiteSpace(DateEndText))
        {
            if (!BeijingTime.TryParseDate(DateEndText.Trim(), out var d)) { await Dialogs.ShowWarningAsync("结束日期格式错误", "请使用 YYYY-MM-DD。"); return; }
            endStr = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsLoading = true;
        try
        {
            Items.Clear();
            if (IsSupplier)
            {
                var data = await ApiClient.GetSupplierInvoicesAsync(new SupplierInvoicePageQuery
                {
                    Page = CurrentPage, Size = 20,
                    Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim(),
                    SupplierId = string.IsNullOrWhiteSpace(SelectedSupplier?.Id) ? null : SelectedSupplier.Id,
                    OperatingEntityId = string.IsNullOrWhiteSpace(SelectedEntity?.Id) ? null : SelectedEntity.Id,
                    Status = string.IsNullOrWhiteSpace(SelectedStatus?.Value) ? null : SelectedStatus.Value,
                    TaxRate = string.IsNullOrWhiteSpace(SelectedTaxRate?.Value) ? null : SelectedTaxRate.Value,
                    DateStart = startStr, DateEnd = endStr
                }, ct);
                if (ct.IsCancellationRequested) return;
                foreach (var it in data.List ?? []) Items.Add(new InvoiceRowVm(it, CanEdit, CanVoid));
                TotalCount = data.Total;
                Summary = data.Summary ?? new CustomerInvoiceSummary();
            }
            else
            {
                var data = await ApiClient.GetCustomerInvoicesAsync(new CustomerDocumentPageQuery
                {
                    Page = CurrentPage, Size = 20,
                    Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim(),
                    CustomerId = string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? null : SelectedCustomer.Id,
                    OperatingEntityId = string.IsNullOrWhiteSpace(SelectedEntity?.Id) ? null : SelectedEntity.Id,
                    Status = string.IsNullOrWhiteSpace(SelectedStatus?.Value) ? null : SelectedStatus.Value,
                    TaxRate = string.IsNullOrWhiteSpace(SelectedTaxRate?.Value) ? null : SelectedTaxRate.Value,
                    DateStart = startStr, DateEnd = endStr
                }, ct);
                if (ct.IsCancellationRequested) return;
                foreach (var it in data.List ?? []) Items.Add(new InvoiceRowVm(it, CanEdit, CanVoid));
                TotalCount = data.Total;
                Summary = data.Summary ?? new CustomerInvoiceSummary();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { OnNotify($"加载{KindLabel}失败：{ApiErrorFormatter.Format(ex)}", true); }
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

public sealed class CustomerInvoiceListViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    : InvoiceListViewModelBase(isSupplier: false, apiClient, session, dialogs, onNotify);

public sealed class SupplierInvoiceListViewModel(IWmsApiClient apiClient, UserSession session, ILinuxDialogService dialogs, Action<string, bool> onNotify)
    : InvoiceListViewModelBase(isSupplier: true, apiClient, session, dialogs, onNotify);
