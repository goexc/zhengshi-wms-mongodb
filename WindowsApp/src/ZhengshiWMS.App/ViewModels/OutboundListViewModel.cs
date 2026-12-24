using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Printing;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.ViewModels;

public sealed class OutboundOrderRowVm
{
    public OutboundOrderItem Raw { get; }

    public string Code => Raw.Code;
    public string Type => Raw.Type;
    public string Status => Raw.Status;
    public string CustomerName => Raw.CustomerName;
    public string OperatingEntityDisplayName => string.IsNullOrWhiteSpace(Raw.OperatingEntityDisplayName) ? "-" : Raw.OperatingEntityDisplayName;
    public string AmountText => Raw.TotalAmount.ToString("0.00");
    public string DepartureText => BeijingTime.FormatDateTime(Raw.DepartureTime);
    public string ReceiptText => BeijingTime.FormatDateTime(Raw.ReceiptTime);
    public string Remark => Raw.Remark;
    public int AnnexCount => Raw.Annex?.Count ?? 0;

    public string ProgressBadge
    {
        get
        {
            if (Raw.Status == OutboundStatuses.Dispatched)
            {
                return string.IsNullOrWhiteSpace(Raw.RejectReason) ? "待现场签收" : $"财务退回：{Raw.RejectReason}";
            }
            var parts = new List<string>();
            if (Raw.FinanceStatus == "pending_review") parts.Add("待财务核价");
            else if (Raw.FinanceStatus == "approved") parts.Add("已核价");
            if (Raw.DeliveryHasMark) parts.Add("纸单有涂改");
            else if (Raw.DeliveryChanged) parts.Add("实交有调整");
            return parts.Count > 0 ? string.Join(" · ", parts) : "已签收";
        }
    }

    public OutboundOrderRowVm(OutboundOrderItem raw) => Raw = raw;
}

public sealed partial class OutboundListViewModel : ObservableObject, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly UserSession _session;
    private readonly IDialogService _dialogs;
    private readonly Action _onOpenNewDispatch;
    private readonly Action<OutboundOrderItem> _onOpenEditDispatch;
    private readonly Action _onOpenFastReceipt;
    private readonly Action<string, bool> _onNotify;

    private CancellationTokenSource? _listCts;
    private CancellationTokenSource? _materialsCts;

    public ObservableCollection<OutboundOrderRowVm> Orders { get; } = [];
    public ObservableCollection<OutboundOrderMaterial> SelectedMaterials { get; } = [];
    public ObservableCollection<CustomerItem> CustomerFilterOptions { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntityFilterOptions { get; } = [];

    public IReadOnlyList<string> OrderTypeOptions { get; } = ["全部类型", OutboundTypes.Sale, OutboundTypes.Sample, OutboundTypes.Gift];
    public IReadOnlyList<int> PageSizeOptions { get; } = [10, 20, 50];

    [ObservableProperty] private string _scanCode = string.Empty;
    [ObservableProperty] private string _scanHint = "扫码枪扫送货单二维码，或输入单号按回车即可快速查单";
    [ObservableProperty] private bool _scanHitPendingReceipt;
    [ObservableProperty] private bool _isAdvancedFilterOpen;

    [ObservableProperty] private int _queueIndex; // 0: 待签收, 1: 待核价, 2: 已签收, 3: 全部
    [ObservableProperty] private string _filterCode = string.Empty;
    [ObservableProperty] private string _filterModel = string.Empty;
    [ObservableProperty] private string _selectedType = "全部类型";
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private DateTime? _startDate;
    [ObservableProperty] private DateTime? _endDate;

    [ObservableProperty] private OutboundOrderRowVm? _selectedOrder;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 20;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private string _jumpPageText = "1";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isLoadingMaterials;
    [ObservableProperty] private bool _isActionBusy;
    [ObservableProperty] private string _summaryText = "正在加载发货单……";

    public bool ShowPriceColumn { get; }
    public bool CanDispatch { get; }
    public bool CanEditUnsigned { get; }
    public bool CanReceipt { get; }
    public bool CanFastOutbound { get; }

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling((double)TotalCount / Math.Max(1, PageSize));
    public string PageSummary => $"共 {TotalCount} 张单据 · 第 {CurrentPage} / {TotalPages} 页";

    public bool HasSelectedOrder => SelectedOrder is not null;
    public bool CanEditSelected => HasSelectedOrder && CanEditUnsigned && SelectedOrder!.Raw.Status == OutboundStatuses.Dispatched && !IsActionBusy;
    public bool CanReceiptSelected => HasSelectedOrder && CanReceipt && SelectedOrder!.Raw.Status == OutboundStatuses.Dispatched && !IsActionBusy;
    public bool CanViewAttachments => HasSelectedOrder && SelectedOrder!.AnnexCount > 0 && !IsActionBusy;
    public bool CanPrintOrQr => HasSelectedOrder && !IsActionBusy;

    public bool IsQueuePendingSign => QueueIndex == 0;
    public bool IsQueuePendingFinance => QueueIndex == 1;
    public bool IsQueueSigned => QueueIndex == 2;
    public bool IsQueueAll => QueueIndex == 3;
    public string FilterToggleText => IsAdvancedFilterOpen ? "收起筛选 ▲" : "更多筛选 ▼";

    partial void OnIsAdvancedFilterOpenChanged(bool value) => OnPropertyChanged(nameof(FilterToggleText));

    [RelayCommand]
    private void ToggleAdvancedFilter() => IsAdvancedFilterOpen = !IsAdvancedFilterOpen;

    public OutboundListViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        Action onOpenNewDispatch,
        Action<OutboundOrderItem> onOpenEditDispatch,
        Action onOpenFastReceipt,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _session = session;
        _dialogs = dialogs;
        _onOpenNewDispatch = onOpenNewDispatch;
        _onOpenEditDispatch = onOpenEditDispatch;
        _onOpenFastReceipt = onOpenFastReceipt;
        _onNotify = onNotify;

        var buttons = session.Permissions.Buttons;
        ShowPriceColumn = PermissionChecker.CanViewOutboundPrice(buttons);
        CanDispatch = PermissionChecker.CanDispatchOutbound(buttons);
        CanEditUnsigned = PermissionChecker.CanEditUnsignedOutbound(buttons);
        CanReceipt = PermissionChecker.CanReceiptOutbound(buttons);
        CanFastOutbound = PermissionChecker.CanFastOutbound(buttons);
    }

    public async Task InitializeAsync()
    {
        _ = LoadCustomerOptionsAsync();
        _ = LoadOperatingEntityOptionsAsync();
        await LoadOrdersAsync();
    }

    public Task RefreshAsync() => LoadOrdersAsync();

    [RelayCommand]
    private async Task SwitchQueueAsync(string indexStr)
    {
        if (!int.TryParse(indexStr, out var idx)) return;
        QueueIndex = idx;
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    partial void OnQueueIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsQueuePendingSign));
        OnPropertyChanged(nameof(IsQueuePendingFinance));
        OnPropertyChanged(nameof(IsQueueSigned));
        OnPropertyChanged(nameof(IsQueueAll));
    }

    partial void OnPageSizeChanged(int value)
    {
        CurrentPage = 1;
        _ = LoadOrdersAsync();
    }

    partial void OnSelectedOrderChanged(OutboundOrderRowVm? value)
    {
        NotifyActionStates();
        _ = LoadSelectedMaterialsAsync(value?.Raw);
    }

    partial void OnIsActionBusyChanged(bool value) => NotifyActionStates();

    private void NotifyActionStates()
    {
        OnPropertyChanged(nameof(HasSelectedOrder));
        OnPropertyChanged(nameof(CanEditSelected));
        OnPropertyChanged(nameof(CanReceiptSelected));
        OnPropertyChanged(nameof(CanViewAttachments));
        OnPropertyChanged(nameof(CanPrintOrQr));
    }

    private async Task LoadCustomerOptionsAsync()
    {
        try
        {
            var customers = await _apiClient.GetCustomersAsync();
            CustomerFilterOptions.Clear();
            CustomerFilterOptions.Add(new CustomerItem { Id = string.Empty, Name = "全部客户" });
            foreach (var c in customers)
            {
                CustomerFilterOptions.Add(c);
            }
            SelectedCustomer = CustomerFilterOptions[0];
        }
        catch
        {
            // 客户筛选项加载失败不阻塞列表主加载
        }
    }

    private async Task LoadOperatingEntityOptionsAsync()
    {
        try
        {
            var entities = await _apiClient.GetOperatingEntityOptionsAsync("all");
            OperatingEntityFilterOptions.Clear();
            OperatingEntityFilterOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部经营主体", ShortName = "全部经营主体" });
            foreach (var e in entities)
            {
                OperatingEntityFilterOptions.Add(e);
            }
            SelectedOperatingEntity = OperatingEntityFilterOptions[0];
        }
        catch
        {
            // 经营主体筛选项加载失败不阻塞列表主加载
        }
    }

    [RelayCommand]
    private async Task QueryAsync()
    {
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task ResetFiltersAsync()
    {
        FilterCode = string.Empty;
        FilterModel = string.Empty;
        SelectedType = "全部类型";
        SelectedCustomer = CustomerFilterOptions.FirstOrDefault();
        SelectedOperatingEntity = OperatingEntityFilterOptions.FirstOrDefault();
        StartDate = null;
        EndDate = null;
        ScanCode = string.Empty;
        ScanHitPendingReceipt = false;
        ScanHint = "支持 USB 扫码枪直接扫描 A5 送货单二维码，回车自动定位单据。";
        CurrentPage = 1;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task ScanLookupAsync()
    {
        var code = ScanCode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(code))
        {
            ScanHint = "请输入或扫描送货单号。";
            return;
        }

        QueueIndex = 3; // 切到全部队列确保不会因状态过滤漏掉
        FilterCode = code;
        CurrentPage = 1;
        await LoadOrdersAsync();

        var exact = Orders.FirstOrDefault(x => string.Equals(x.Code.Trim(), code, StringComparison.OrdinalIgnoreCase))
                    ?? Orders.FirstOrDefault();
        if (exact is null)
        {
            ScanHitPendingReceipt = false;
            ScanHint = $"未查询到单号「{code}」，请检查是否已输入完整或单据不存在。";
            _onNotify($"未找到单号 {code}", true);
            return;
        }

        SelectedOrder = exact;
        if (exact.Status == OutboundStatuses.Dispatched)
        {
            ScanHitPendingReceipt = true;
            ScanHint = $"已定位待签收单据 {exact.Code}（客户：{exact.CustomerName}），请核对后点击「确认签收」或「打印送货单」。";
            _onNotify($"扫码命中待签收单据 {exact.Code}", false);
        }
        else
        {
            ScanHitPendingReceipt = false;
            ScanHint = $"已定位单据 {exact.Code}（客户：{exact.CustomerName} · 当前状态：{exact.Status}）。";
            _onNotify($"扫码定位单据 {exact.Code}（{exact.Status}）", false);
        }
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (CurrentPage <= 1) return;
        CurrentPage--;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (CurrentPage >= TotalPages) return;
        CurrentPage++;
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private async Task JumpToPageAsync()
    {
        if (!int.TryParse(JumpPageText?.Trim(), out var target))
        {
            JumpPageText = CurrentPage.ToString();
            return;
        }
        CurrentPage = Math.Clamp(target, 1, TotalPages);
        await LoadOrdersAsync();
    }

    [RelayCommand]
    private void NewDispatch() => _onOpenNewDispatch();

    [RelayCommand]
    private void OpenFastReceipt() => _onOpenFastReceipt();

    [RelayCommand]
    private void EditSelected()
    {
        if (SelectedOrder is null) return;
        _onOpenEditDispatch(SelectedOrder.Raw);
    }

    [RelayCommand]
    private async Task PrintSelectedAsync()
    {
        if (SelectedOrder is null || IsActionBusy) return;
        var order = SelectedOrder.Raw;
        IsActionBusy = true;
        _onNotify($"正在读取送货单 {order.Code} 最新明细准备打印……", false);
        try
        {
            var materials = await _apiClient.GetOutboundMaterialsAsync(order.Code);
            var companyName = DeliveryPrintTitleResolver.Resolve(order, _session.CompanyName);
            if (string.IsNullOrWhiteSpace(companyName))
            {
                try
                {
                    var profile = await _apiClient.GetProfileAsync();
                    companyName = DeliveryPrintTitleResolver.Resolve(order, profile.CompanyName);
                }
                catch { }
            }
            var doc = new DeliveryPrintDocument(order, materials, companyName);
            _dialogs.ShowDeliveryPrintPreview(doc);
            _onNotify($"已关闭 {order.Code} 打印预览", false);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("无法生成送货单", ApiErrorFormatter.Format(ex));
        }
        finally
        {
            IsActionBusy = false;
        }
    }

    [RelayCommand]
    private void ShowQrCode()
    {
        if (SelectedOrder is null) return;
        var order = SelectedOrder.Raw;
        _dialogs.ShowOrderQrCode(order, () => _ = PrintSelectedAsync());
    }

    [RelayCommand]
    private async Task ConfirmReceiptSelectedAsync()
    {
        if (SelectedOrder is null || !CanReceiptSelected) return;
        var order = SelectedOrder.Raw;
        if (_dialogs.ShowConfirmReceiptDialog(order))
        {
            ScanHitPendingReceipt = false;
            _onNotify($"送货单 {order.Code} 已确认签收，流转至财务【待核价】", false);
            await LoadOrdersAsync();
        }
    }

    [RelayCommand]
    private void ViewAttachments()
    {
        if (SelectedOrder is null || SelectedOrder.AnnexCount == 0) return;
        _dialogs.ShowAttachments($"签字回单 - {SelectedOrder.Code}", SelectedOrder.Raw.Annex);
    }

    private async Task LoadOrdersAsync()
    {
        _listCts?.Cancel();
        _listCts?.Dispose();
        _listCts = new CancellationTokenSource();
        var ct = _listCts.Token;

        IsLoading = true;
        SummaryText = "正在查询线上发货单……";

        var query = new OutboundOrdersQuery
        {
            Page = CurrentPage,
            Size = PageSize,
            Code = FilterCode?.Trim(),
            Model = FilterModel?.Trim(),
            Type = SelectedType == "全部类型" ? null : SelectedType,
            CustomerId = string.IsNullOrWhiteSpace(SelectedCustomer?.Id) ? null : SelectedCustomer.Id,
            OperatingEntityId = string.IsNullOrWhiteSpace(SelectedOperatingEntity?.Id) ? null : SelectedOperatingEntity.Id,
            StartTime = StartDate.HasValue ? BeijingTime.StartOfDayUnix(StartDate.Value) : null,
            EndTime = EndDate.HasValue ? BeijingTime.EndOfDayUnix(EndDate.Value) : null
        };

        switch (QueueIndex)
        {
            case 0:
                query.Status = OutboundStatuses.Dispatched;
                break;
            case 1:
                query.Status = OutboundStatuses.Signed;
                query.PendingFinance = 1;
                break;
            case 2:
                query.Status = OutboundStatuses.Signed;
                break;
        }

        try
        {
            var prevCode = SelectedOrder?.Code;
            var page = await _apiClient.GetOutboundOrdersAsync(query, ct);
            if (ct.IsCancellationRequested) return;

            Orders.Clear();
            foreach (var item in page.List)
            {
                Orders.Add(new OutboundOrderRowVm(item));
            }

            TotalCount = page.Total;
            JumpPageText = CurrentPage.ToString();
            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(PageSummary));
            SummaryText = Orders.Count == 0
                ? "当前筛选条件下没有发货单。"
                : $"已加载 {Orders.Count} 条记录（共 {TotalCount} 条）";

            SelectedOrder = Orders.FirstOrDefault(x => string.Equals(x.Code, prevCode, StringComparison.OrdinalIgnoreCase))
                            ?? Orders.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
            // 旧查询被新查询取消
        }
        catch (Exception ex)
        {
            SummaryText = $"查询失败：{ApiErrorFormatter.Format(ex)}";
            _onNotify(SummaryText, true);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
            }
        }
    }

    private async Task LoadSelectedMaterialsAsync(OutboundOrderItem? order)
    {
        _materialsCts?.Cancel();
        _materialsCts?.Dispose();
        _materialsCts = null;
        SelectedMaterials.Clear();

        if (order is null || string.IsNullOrWhiteSpace(order.Code))
        {
            return;
        }

        _materialsCts = new CancellationTokenSource();
        var ct = _materialsCts.Token;
        IsLoadingMaterials = true;
        try
        {
            var mats = await _apiClient.GetOutboundMaterialsAsync(order.Code, ct);
            if (ct.IsCancellationRequested) return;
            foreach (var m in mats)
            {
                SelectedMaterials.Add(m);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _onNotify($"加载单据明细失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoadingMaterials = false;
            }
        }
    }

    public void Dispose()
    {
        _listCts?.Cancel();
        _listCts?.Dispose();
        _materialsCts?.Cancel();
        _materialsCts?.Dispose();
    }
}
