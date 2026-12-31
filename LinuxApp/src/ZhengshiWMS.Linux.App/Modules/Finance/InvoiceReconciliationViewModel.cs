using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public sealed record ReconciliationMonthRowVm(
    string Month,
    string BusinessText,
    string InvoiceText,
    string DeltaText,
    string CumulativeGapText,
    string UnpricedText);

public sealed partial class ReconciliationPartnerRowVm : ObservableObject
{
    public InvoiceReconciliationPartner Raw { get; }
    public string PartnerName => Raw.PartnerName;
    public string EntityName => !string.IsNullOrWhiteSpace(Raw.OperatingEntityShortName) ? Raw.OperatingEntityShortName : (string.IsNullOrWhiteSpace(Raw.OperatingEntityName) ? "—" : Raw.OperatingEntityName);
    public string TaxLabel => TaxModes.PartnerLabel(Raw.DefaultTaxMode);
    public string OpeningDateText => Raw.OpeningAsOfDate > 0 ? BeijingTime.FormatDate(Raw.OpeningAsOfDate) : "未设";
    public string OpeningBalanceText => $"¥{OutboundDomainHelper.FormatMoney3(Raw.OpeningBalance)}";
    public string RangeStartText => $"¥{OutboundDomainHelper.FormatMoney3(Raw.RangeStartBalance)}";
    public string PeriodBusinessText => $"¥{OutboundDomainHelper.FormatMoney3(Raw.PeriodBusinessAmount)}";
    public string PeriodInvoiceText => $"¥{OutboundDomainHelper.FormatMoney3(Raw.PeriodInvoiceAmount)}";
    public string ClosingGapText => $"¥{OutboundDomainHelper.FormatMoney3(Raw.ClosingGap)}";
    public string UnpricedHint => Raw.UnpricedCount > 0 ? $"含 {Raw.UnpricedCount} 项未定价" : string.Empty;
    public bool HasUnpriced => Raw.UnpricedCount > 0;
    public IReadOnlyList<ReconciliationMonthRowVm> MonthlyRows { get; }
    public bool HasMonthly => MonthlyRows.Count > 0;

    [ObservableProperty] private bool _isExpanded;
    public string ExpandButtonText => IsExpanded ? "收起月度" : $"月度({MonthlyRows.Count})";

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ExpandButtonText));

    public ReconciliationPartnerRowVm(InvoiceReconciliationPartner raw)
    {
        Raw = raw;
        MonthlyRows = (raw.Monthly ?? []).Select(m => new ReconciliationMonthRowVm(
            m.Month,
            $"¥{OutboundDomainHelper.FormatMoney3(m.BusinessAmount)}",
            $"¥{OutboundDomainHelper.FormatMoney3(m.InvoiceAmount)}",
            $"¥{OutboundDomainHelper.FormatMoney3(m.DeltaAmount)}",
            $"¥{OutboundDomainHelper.FormatMoney3(m.CumulativeGap)}",
            m.UnpricedCount > 0 ? $"{m.UnpricedCount}项" : "—")).ToList();
    }
}

public sealed partial class InvoiceReconciliationViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly IExcelReportExporter _excelExporter;
    private readonly Action<string, bool> _onNotify;
    private CancellationTokenSource? _loadCts;
    private bool _optionsLoaded;

    public ObservableCollection<ReconciliationPartnerRowVm> Partners { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];

    [ObservableProperty] private string _side = FinanceDocumentStatuses.SideCustomer;
    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private OperatingEntityOption? _selectedEntity;
    [ObservableProperty] private string _dateStartText;
    [ObservableProperty] private string _dateEndText;
    [ObservableProperty] private bool _onlyNonzero;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private InvoiceReconciliationSummary _summary = new();

    public bool CanEditOpening { get; }
    public bool IsCustomerSide => string.Equals(Side, FinanceDocumentStatuses.SideCustomer, StringComparison.OrdinalIgnoreCase);
    public bool IsSupplierSide => !IsCustomerSide;
    public string BusinessColumnHeader => IsCustomerSide ? "本期应开票(销项)" : "本期应收票(进项)";
    public string InvoiceColumnHeader => IsCustomerSide ? "本期已开票" : "本期已收票";
    public string GapColumnHeader => IsCustomerSide ? "期末未开票差额" : "期末未收票差额";

    public string PartnerCountText => $"{Summary.PartnerCount} 家";
    public string TotalOpeningText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.TotalOpeningBalance)}";
    public string TotalBusinessText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.TotalBusinessAmount)}";
    public string TotalInvoiceText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.TotalInvoiceAmount)}";
    public string TotalGapText => $"¥{OutboundDomainHelper.FormatMoney3(Summary.TotalClosingGap)}";
    public bool HasUnpricedTotal => Summary.TotalUnpricedCount > 0;
    public string UnpricedSummaryText => $"注意：当前统计区间存在 {Summary.TotalUnpricedCount} 条未定价明细（按 0 元暂计）";
    public bool IsEmpty => !IsLoading && Partners.Count == 0;
    public bool CanExport => !IsLoading && Partners.Count > 0;

    public InvoiceReconciliationViewModel(
        IWmsApiClient apiClient,
        UserSession session,
        ILinuxDialogService dialogs,
        IExcelReportExporter excelExporter,
        Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _excelExporter = excelExporter;
        _onNotify = onNotify;
        CanEditOpening = PermissionChecker.CanEditFinanceReconciliationOpening(session.Permissions.Buttons);

        var today = BeijingTime.Today;
        _dateStartText = BeijingTime.FormatDate(new DateTime(today.Year, 1, 1));
        _dateEndText = BeijingTime.FormatDate(today);
    }

    partial void OnSideChanged(string value)
    {
        OnPropertyChanged(nameof(IsCustomerSide));
        OnPropertyChanged(nameof(IsSupplierSide));
        OnPropertyChanged(nameof(BusinessColumnHeader));
        OnPropertyChanged(nameof(InvoiceColumnHeader));
        OnPropertyChanged(nameof(GapColumnHeader));
    }

    partial void OnSummaryChanged(InvoiceReconciliationSummary value)
    {
        OnPropertyChanged(nameof(PartnerCountText));
        OnPropertyChanged(nameof(TotalOpeningText));
        OnPropertyChanged(nameof(TotalBusinessText));
        OnPropertyChanged(nameof(TotalInvoiceText));
        OnPropertyChanged(nameof(TotalGapText));
        OnPropertyChanged(nameof(HasUnpricedTotal));
        OnPropertyChanged(nameof(UnpricedSummaryText));
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_optionsLoaded) { _optionsLoaded = true; _ = LoadEntitiesAsync(); }
        if (Partners.Count == 0) await LoadAsync();
    }

    public Task RefreshPageAsync() => LoadAsync();

    private async Task LoadEntitiesAsync()
    {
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

    [RelayCommand]
    private async Task SwitchSideAsync(string? target)
    {
        Side = string.Equals(target, FinanceDocumentStatuses.SideSupplier, StringComparison.OrdinalIgnoreCase)
            ? FinanceDocumentStatuses.SideSupplier
            : FinanceDocumentStatuses.SideCustomer;
        await LoadAsync();
    }

    [RelayCommand] private Task QueryAsync() => LoadAsync();

    [RelayCommand]
    private void ToggleExpand(ReconciliationPartnerRowVm? row)
    {
        if (row is not null && row.HasMonthly) row.IsExpanded = !row.IsExpanded;
    }

    [RelayCommand]
    private async Task EditOpeningAsync(ReconciliationPartnerRowVm? row)
    {
        if (row is null || !CanEditOpening) return;
        if (await _dialogs.ShowInvoiceOpeningDialogAsync(Side, row.Raw))
        {
            _onNotify($"已更新「{row.PartnerName}」发票期初差额", false);
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task ExportExcelAsync()
    {
        if (!CanExport) return;
        var sideLabel = IsCustomerSide ? "客户销项" : "供应商进项";
        var defaultName = $"发票差额对账-{sideLabel}-{DateStartText}-{DateEndText}.xlsx";
        var path = await _dialogs.PickSaveFileAsync("导出进销项发票差额对账表", defaultName, "xlsx", "Excel 工作簿");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var summaryRows = Partners.Select(p => (IReadOnlyList<object?>)
            [
                p.PartnerName,
                p.EntityName,
                p.TaxLabel,
                p.OpeningDateText,
                p.Raw.OpeningBalance,
                p.Raw.RangeStartBalance,
                p.Raw.PeriodBusinessAmount,
                p.Raw.PeriodInvoiceAmount,
                p.Raw.ClosingGap,
                p.Raw.UnpricedCount
            ]).ToList();

            var monthlyRows = new List<IReadOnlyList<object?>>();
            foreach (var p in Partners)
            {
                foreach (var m in p.Raw.Monthly ?? [])
                {
                    monthlyRows.Add([p.PartnerName, m.Month, m.BusinessAmount, m.InvoiceAmount, m.DeltaAmount, m.CumulativeGap, m.UnpricedCount]);
                }
            }

            var sheets = new List<ExcelTableSheet>
            {
                new(
                    SheetName: $"{sideLabel}差额汇总",
                    TitleBanner: $"正时 WMS · {sideLabel}发票差额对账汇总表",
                    SubtitleBanner: $"统计周期：{DateStartText} 至 {DateEndText} ｜ 共 {Summary.PartnerCount} 家单位",
                    Headers: ["往来单位", "经营主体", "默认计税", "期初日期", "期初差额", "区间期初", BusinessColumnHeader, InvoiceColumnHeader, GapColumnHeader, "未定价项"],
                    Rows: summaryRows)
            };
            if (monthlyRows.Count > 0)
            {
                sheets.Add(new ExcelTableSheet(
                    SheetName: "按月对账明细",
                    TitleBanner: $"正时 WMS · {sideLabel}按月差额明细",
                    SubtitleBanner: $"统计周期：{DateStartText} 至 {DateEndText}",
                    Headers: ["往来单位", "月份", BusinessColumnHeader, InvoiceColumnHeader, "当月差额", "累计差额", "未定价项"],
                    Rows: monthlyRows));
            }

            _excelExporter.ExportWorkbook(path, sheets);
            _onNotify($"发票差额对账表已导出至：{path}", false);
            await _dialogs.ShowInfoAsync("导出成功", $"Excel 文件已保存至：\n{path}");
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("导出失败", ex.Message); }
    }

    private async Task LoadAsync()
    {
        if (!BeijingTime.TryParseDate(DateStartText?.Trim() ?? string.Empty, out var sDate)
            || !BeijingTime.TryParseDate(DateEndText?.Trim() ?? string.Empty, out var eDate))
        {
            await _dialogs.ShowWarningAsync("日期格式错误", "请使用 YYYY-MM-DD 格式填写起止日期。");
            return;
        }
        if (sDate > eDate)
        {
            await _dialogs.ShowWarningAsync("日期范围无效", "开始日期不能晚于结束日期。");
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsLoading = true;
        OnPropertyChanged(nameof(CanExport));
        try
        {
            var data = await _apiClient.GetInvoiceReconciliationAsync(new InvoiceReconciliationQuery
            {
                Side = Side,
                Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim(),
                OperatingEntityId = string.IsNullOrWhiteSpace(SelectedEntity?.Id) ? null : SelectedEntity.Id,
                DateStart = sDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                DateEnd = eDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                OnlyNonzero = OnlyNonzero
            }, ct);
            if (ct.IsCancellationRequested) return;

            Partners.Clear();
            foreach (var p in data.List ?? []) Partners.Add(new ReconciliationPartnerRowVm(p));
            Summary = data.Summary ?? new InvoiceReconciliationSummary();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _onNotify($"加载差额对账失败：{ApiErrorFormatter.Format(ex)}", true); }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(IsEmpty));
                OnPropertyChanged(nameof(CanExport));
            }
        }
    }

    public void Dispose() { _loadCts?.Cancel(); _loadCts?.Dispose(); }
}
