using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Finance;

public sealed class ReconciliationPartnerRowVm
{
    public InvoiceReconciliationPartner Raw { get; }
    public string PartnerId => Raw.PartnerId;
    public string PartnerName => Raw.PartnerName;
    public string EntityDisplay => FinanceDomainHelper.FormatOperatingEntityDisplay(Raw.OperatingEntityShortName, Raw.OperatingEntityName);
    public string TaxModeLabel => string.Equals(TaxModes.Normalize(Raw.DefaultTaxMode), TaxModes.Excluded, StringComparison.Ordinal) ? "主要非税" : "主要含税";
    public string OpeningAsOfText => Raw.OpeningAsOfDate > 0 ? BeijingTime.FormatDate(Raw.OpeningAsOfDate) : "—";
    public string OpeningBalanceText => FinanceDomainHelper.FormatMoney2(Raw.OpeningBalance);
    public string RangeStartBalanceText => FinanceDomainHelper.FormatMoney2(Raw.RangeStartBalance);
    public string PeriodBusinessText => FinanceDomainHelper.FormatMoney2(Raw.PeriodBusinessAmount);
    public string PeriodInvoiceText => FinanceDomainHelper.FormatMoney2(Raw.PeriodInvoiceAmount);
    public string ClosingGapText => FinanceDomainHelper.FormatMoney2(Raw.ClosingGap);
    public bool IsPositiveGap => Raw.ClosingGap > 0m;
    public bool IsNegativeGap => Raw.ClosingGap < 0m;
    public int UnpricedCount => Raw.UnpricedCount;
    public string UnpricedText => Raw.UnpricedCount > 0 ? $"{Raw.UnpricedCount} 项" : "—";
    public bool HasUnpriced => Raw.UnpricedCount > 0;
    public string ReconciledUntilText => Raw.ReconciledUntilDate > 0 ? BeijingTime.FormatDate(Raw.ReconciledUntilDate) : "—";
    public IReadOnlyList<ReconciliationMonthRowVm> MonthlyRows { get; }

    public ReconciliationPartnerRowVm(InvoiceReconciliationPartner raw)
    {
        Raw = raw;
        MonthlyRows = raw.Monthly.Select(m => new ReconciliationMonthRowVm(m)).ToList();
    }
}

public sealed class ReconciliationMonthRowVm
{
    public InvoiceReconciliationMonth Raw { get; }
    public string Month => Raw.Month;
    public string BusinessAmountText => FinanceDomainHelper.FormatMoney2(Raw.BusinessAmount);
    public string InvoiceAmountText => FinanceDomainHelper.FormatMoney2(Raw.InvoiceAmount);
    public string DeltaAmountText => FinanceDomainHelper.FormatMoney2(Raw.DeltaAmount);
    public string CumulativeGapText => FinanceDomainHelper.FormatMoney2(Raw.CumulativeGap);
    public bool IsPositiveCumulative => Raw.CumulativeGap > 0m;
    public string UnpricedText => Raw.UnpricedCount > 0 ? $"{Raw.UnpricedCount} 项" : "—";

    public ReconciliationMonthRowVm(InvoiceReconciliationMonth raw) => Raw = raw;
}

/// <summary>
/// 发票差额对账 ViewModel（供应商进项 / 客户销项双视角，按月时间轴明细、期初设置、关账锁与 Excel 导出）。
/// </summary>
public sealed partial class InvoiceReconciliationViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly IExcelReportExporter _excelExporter;
    private readonly Action<string, bool> _onNotify;
    private InvoiceReconciliationData? _lastData;
    private string _searchedDateStart = string.Empty;
    private string _searchedDateEnd = string.Empty;
    private string? _searchedEntityName;
    private CancellationTokenSource? _loadCts;
    private int _loadGeneration;

    public bool CanView { get; }
    public bool CanEditOpening { get; }

    public ObservableCollection<OperatingEntityOption> EntityFilterOptions { get; } = [];
    public ObservableCollection<ReconciliationPartnerRowVm> Partners { get; } = [];
    public ObservableCollection<ReconciliationMonthRowVm> SelectedMonthlyRows { get; } = [];

    [ObservableProperty] private string _side = FinanceDocumentStatuses.SideSupplier;
    [ObservableProperty] private string _filterKeyword = string.Empty;
    [ObservableProperty] private string _filterOperatingEntityId = string.Empty;
    [ObservableProperty] private string _filterDateStart = string.Empty;
    [ObservableProperty] private string _filterDateEnd = string.Empty;
    [ObservableProperty] private bool _onlyNonzero;
    [ObservableProperty] private ReconciliationPartnerRowVm? _selectedPartner;

    [ObservableProperty] private int _partnerCount;
    [ObservableProperty] private string _totalOpeningText = "¥0.00";
    [ObservableProperty] private string _totalBusinessText = "¥0.00";
    [ObservableProperty] private string _totalInvoiceText = "¥0.00";
    [ObservableProperty] private string _totalClosingGapText = "¥0.00";
    [ObservableProperty] private int _totalUnpricedCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public bool IsSupplierSide => string.Equals(Side, FinanceDocumentStatuses.SideSupplier, StringComparison.OrdinalIgnoreCase);
    public bool IsCustomerSide => string.Equals(Side, FinanceDocumentStatuses.SideCustomer, StringComparison.OrdinalIgnoreCase);
    public string PartnerColumnHeader => IsSupplierSide ? "供应商" : "客户";
    public string BusinessKpiLabel => IsSupplierSide ? "本期采购/外协含税实收" : "本期已签收含税出库(扣退货)";
    public string InvoiceKpiLabel => IsSupplierSide ? "本期有效进项发票" : "本期有效销项发票";
    public string ClosingGapKpiLabel => IsSupplierSide ? "期末未收票差额" : "期末待开票差额";
    public bool HasUnpricedWarning => TotalUnpricedCount > 0;
    public string UnpricedWarningText => $"存在 {TotalUnpricedCount} 项未定价记录，补价后差额会自动更新，当前差额暂未完整。";
    public string MonthlyPanelTitle => SelectedPartner is null
        ? "按月时间轴明细（请在上方选择一家往来单位）"
        : $"按月时间轴明细 · {SelectedPartner.PartnerName}（区间期初：{SelectedPartner.RangeStartBalanceText}，期末差额：{SelectedPartner.ClosingGapText}）";

    public InvoiceReconciliationViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        IDialogService dialogs,
        IExcelReportExporter excelExporter,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _excelExporter = excelExporter;
        _onNotify = onNotify;

        var buttons = session.Permissions.Buttons;
        CanView = PermissionChecker.CanViewFinanceReconciliation(buttons);
        CanEditOpening = PermissionChecker.CanEditFinanceReconciliationOpening(buttons);
    }

    partial void OnSideChanged(string value)
    {
        OnPropertyChanged(nameof(IsSupplierSide));
        OnPropertyChanged(nameof(IsCustomerSide));
        OnPropertyChanged(nameof(PartnerColumnHeader));
        OnPropertyChanged(nameof(BusinessKpiLabel));
        OnPropertyChanged(nameof(InvoiceKpiLabel));
        OnPropertyChanged(nameof(ClosingGapKpiLabel));
    }

    partial void OnTotalUnpricedCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasUnpricedWarning));
        OnPropertyChanged(nameof(UnpricedWarningText));
    }

    partial void OnSelectedPartnerChanged(ReconciliationPartnerRowVm? value)
    {
        SelectedMonthlyRows.Clear();
        if (value is not null)
        {
            foreach (var m in value.MonthlyRows)
            {
                SelectedMonthlyRows.Add(m);
            }
        }
        OnPropertyChanged(nameof(MonthlyPanelTitle));
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!CanView) return;
        await LoadEntityOptionsAsync();
        await LoadAsync();
    }

    public Task RefreshPageAsync() => CanView ? LoadAsync() : Task.CompletedTask;

    private async Task LoadEntityOptionsAsync()
    {
        try
        {
            var list = await _apiClient.GetOperatingEntityOptionsAsync("all");
            EntityFilterOptions.Clear();
            EntityFilterOptions.Add(new OperatingEntityOption { Id = string.Empty, Name = "全部我方主体" });
            foreach (var item in list)
            {
                EntityFilterOptions.Add(item);
            }
        }
        catch
        {
            // non-fatal
        }
    }

    [RelayCommand]
    public async Task SwitchSideAsync(string targetSide)
    {
        if (string.Equals(Side, targetSide, StringComparison.OrdinalIgnoreCase)) return;
        Side = targetSide;
        FilterKeyword = string.Empty;
        FilterDateStart = string.Empty;
        FilterDateEnd = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ApplyDatePresetAsync(string preset)
    {
        var today = BeijingTime.Today;
        switch (preset)
        {
            case "this_month":
                FilterDateStart = BeijingTime.FormatDate(new DateTime(today.Year, today.Month, 1));
                FilterDateEnd = BeijingTime.FormatDate(today);
                break;
            case "this_quarter":
                var qStartMonth = ((today.Month - 1) / 3) * 3 + 1;
                FilterDateStart = BeijingTime.FormatDate(new DateTime(today.Year, qStartMonth, 1));
                FilterDateEnd = BeijingTime.FormatDate(today);
                break;
            case "this_year":
                FilterDateStart = BeijingTime.FormatDate(new DateTime(today.Year, 1, 1));
                FilterDateEnd = BeijingTime.FormatDate(today);
                break;
            default:
                FilterDateStart = string.Empty;
                FilterDateEnd = string.Empty;
                break;
        }
        await LoadAsync();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (!CanView) return;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        var generation = ++_loadGeneration;

        IsLoading = true;
        ErrorMessage = string.Empty;
        var prevPartnerId = SelectedPartner?.PartnerId;
        var sideSnap = Side;
        var dateStartSnap = FilterDateStart;
        var dateEndSnap = FilterDateEnd;
        var entityIdSnap = FilterOperatingEntityId;
        var entityNameSnap = EntityFilterOptions.FirstOrDefault(e => string.Equals(e.Id, entityIdSnap, StringComparison.Ordinal))?.DisplayName;
        try
        {
            var data = await _apiClient.GetInvoiceReconciliationAsync(new InvoiceReconciliationQuery
            {
                Side = sideSnap,
                OperatingEntityId = entityIdSnap,
                Keyword = FilterKeyword,
                DateStart = dateStartSnap,
                DateEnd = dateEndSnap,
                OnlyNonzero = OnlyNonzero
            }, ct);
            if (generation != _loadGeneration || ct.IsCancellationRequested) return;

            _lastData = data;
            _searchedDateStart = dateStartSnap;
            _searchedDateEnd = dateEndSnap;
            _searchedEntityName = entityNameSnap;

            PartnerCount = data.Summary.PartnerCount;
            TotalOpeningText = FinanceDomainHelper.FormatMoney2(data.Summary.TotalOpeningBalance);
            TotalBusinessText = FinanceDomainHelper.FormatMoney2(data.Summary.TotalBusinessAmount);
            TotalInvoiceText = FinanceDomainHelper.FormatMoney2(data.Summary.TotalInvoiceAmount);
            TotalClosingGapText = FinanceDomainHelper.FormatMoney2(data.Summary.TotalClosingGap);
            TotalUnpricedCount = data.Summary.TotalUnpricedCount;

            Partners.Clear();
            foreach (var p in data.List)
            {
                Partners.Add(new ReconciliationPartnerRowVm(p));
            }
            SelectedPartner = (!string.IsNullOrWhiteSpace(prevPartnerId) ? Partners.FirstOrDefault(x => x.PartnerId == prevPartnerId) : null)
                              ?? Partners.FirstOrDefault();

            _onNotify($"发票差额对账已加载：{(IsSupplierSide ? "供应商进项" : "客户销项")}共 {PartnerCount} 家", false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (generation == _loadGeneration)
            {
                ErrorMessage = ApiErrorFormatter.Format(ex);
                _onNotify($"加载发票差额对账失败：{ErrorMessage}", true);
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                IsLoading = false;
            }
        }
    }

    [RelayCommand]
    private async Task SetOpeningBalanceAsync(ReconciliationPartnerRowVm? row)
    {
        row ??= SelectedPartner;
        if (row is null || !CanEditOpening) return;

        InvoiceOpeningItem? existingOpening = null;
        try
        {
            var list = await _apiClient.GetInvoiceOpeningsAsync(Side, row.PartnerId);
            existingOpening = list.FirstOrDefault(x => string.Equals(x.PartnerId, row.PartnerId, StringComparison.Ordinal))
                              ?? list.FirstOrDefault();
        }
        catch
        {
            // 拉取期初备注失败时回退使用对账汇总行快照
        }

        if (_dialogs.ShowInvoiceOpeningBalanceDialog(
            Side,
            row.Raw,
            (req, ct) => _apiClient.SaveInvoiceOpeningAsync(req, ct),
            existingOpening))
        {
            _onNotify($"已保存「{row.PartnerName}」发票历史期初差额", false);
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task SetReconciledDateAsync(ReconciliationPartnerRowVm? row)
    {
        row ??= SelectedPartner;
        if (row is null || !CanEditOpening) return;
        var ok = _dialogs.ShowPartnerReconciledDateDialog(
            IsSupplierSide ? "供应商" : "客户",
            row.PartnerName,
            row.Raw.ReconciledUntilDate,
            (dateYmd, ct) => IsSupplierSide
                ? _apiClient.SetSupplierReconciledDateAsync(row.PartnerId, dateYmd, ct)
                : _apiClient.SetCustomerReconciledDateAsync(row.PartnerId, dateYmd, ct));
        if (ok)
        {
            _onNotify($"已更新「{row.PartnerName}」已对账截至日期", false);
            await LoadAsync();
        }
    }

    [RelayCommand]
    public void ExportExcel()
    {
        if (_lastData is null || _lastData.List.Count == 0)
        {
            _dialogs.ShowInfo("暂无数据", "当前条件下没有可导出的发票差额对账数据。");
            return;
        }

        var sideTag = IsSupplierSide ? "供应商进项发票对账" : "客户销项发票对账";
        var defaultName = $"{sideTag}_{BeijingTime.Now:yyyyMMdd_HHmm}.xlsx";
        var path = _dialogs.PickSaveFile("导出发票差额对账 Excel", defaultName, "Excel 工作簿 (*.xlsx)|*.xlsx");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var sheets = FinanceDomainHelper.BuildReconciliationExportSheets(_lastData, _searchedDateStart, _searchedDateEnd, _searchedEntityName);
            _excelExporter.ExportWorkbook(path, sheets);
            _dialogs.ShowInfo("导出成功", $"已导出双工作表对账报表至：\r\n{path}");
            _onNotify($"已导出发票差额对账 Excel：{System.IO.Path.GetFileName(path)}", false);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("导出失败", ApiErrorFormatter.Format(ex));
        }
    }

    public void Dispose()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
    }
}
