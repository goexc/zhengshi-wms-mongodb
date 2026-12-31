using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Partners;

public sealed record LedgerTxTypeOption(string Code, string Label, string Direction);

public sealed record PartnerLedgerRowVm(
    string DateText,
    string TypeLabel,
    string DirectionLabel,
    bool IsIncrease,
    string SourceCode,
    string AmountText,
    string StatusText,
    string Remark,
    string AnnexRef)
{
    public bool HasAnnex => !string.IsNullOrWhiteSpace(AnnexRef);
}

/// <summary>
/// 往来资金流水查看与登记弹窗 ViewModel（客户应收/回款、供应商应付/付款、承运商运费/结算，内置幂等防重键）。
/// </summary>
public sealed partial class PartnerLedgerViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly PartnerLedgerTarget _target;
    private string _pendingIdempotencyKey = Guid.NewGuid().ToString("N");

    public ObservableCollection<PartnerLedgerRowVm> Rows { get; } = [];
    public IReadOnlyList<LedgerTxTypeOption> TxTypeOptions { get; }

    [ObservableProperty] private decimal _primaryBalance;
    [ObservableProperty] private decimal _secondaryBalance;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private bool _anyChanged;

    [ObservableProperty] private LedgerTxTypeOption _selectedTxType;
    [ObservableProperty] private string _txDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private string _amountText = string.Empty;
    [ObservableProperty] private string _sourceCode = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"{KindLabel}往来资金流水 · {_target.PartnerName}";
    public string KindLabel => _target.Kind switch
    {
        PartnerKind.Customer => "客户",
        PartnerKind.Supplier => "供应商",
        _ => "承运商"
    };
    public string PrimaryBalanceLabel => _target.Kind == PartnerKind.Customer ? "当前应收余额" : "当前应付余额";
    public string SecondaryBalanceLabel => _target.Kind == PartnerKind.Customer ? "当前贷项余额" : "当前预付余额";
    public string PrimaryBalanceText => $"¥{OutboundDomainHelper.FormatMoney3(PrimaryBalance)}";
    public string SecondaryBalanceText => $"¥{OutboundDomainHelper.FormatMoney3(SecondaryBalance)}";
    public bool CanAddTransaction => _target.CanAddTransaction;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 20d);
    public string PageSummary => $"共 {TotalCount} 条流水 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrev => !IsLoading && CurrentPage > 1;
    public bool CanNext => !IsLoading && CurrentPage < TotalPages;

    public event Action<bool>? RequestClose;

    public PartnerLedgerViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, PartnerLedgerTarget target)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _target = target;
        _primaryBalance = target.PrimaryBalance;
        _secondaryBalance = target.SecondaryBalance;

        TxTypeOptions = target.Kind switch
        {
            PartnerKind.Customer =>
            [
                new(CustomerTransactionTypes.Payment, "客户回款（冲减应收）", CustomerTransactionTypes.DirectionDecrease),
                new(CustomerTransactionTypes.OpeningAr, "期初应收（增加应收）", CustomerTransactionTypes.DirectionIncrease),
                new(CustomerTransactionTypes.ManualAdjustment, "手工调增应收", CustomerTransactionTypes.DirectionIncrease),
                new(CustomerTransactionTypes.ManualAdjustment, "手工调减应收", CustomerTransactionTypes.DirectionDecrease)
            ],
            PartnerKind.Supplier =>
            [
                new(PartnerTransactionTypes.Payment, "付款结算（冲减应付）", PartnerTransactionTypes.DirectionDecrease),
                new(PartnerTransactionTypes.OpeningAp, "期初应付（增加应付）", PartnerTransactionTypes.DirectionIncrease),
                new(PartnerTransactionTypes.ReturnDebit, "退货/扣款冲减（冲减应付）", PartnerTransactionTypes.DirectionDecrease),
                new(PartnerTransactionTypes.ManualAdjustment, "手工调增应付", PartnerTransactionTypes.DirectionIncrease),
                new(PartnerTransactionTypes.ManualAdjustment, "手工调减应付", PartnerTransactionTypes.DirectionDecrease)
            ],
            _ =>
            [
                new(PartnerTransactionTypes.Payment, "运费结算（冲减应付）", PartnerTransactionTypes.DirectionDecrease),
                new(PartnerTransactionTypes.FreightAp, "补记运费应付（增加应付）", PartnerTransactionTypes.DirectionIncrease),
                new(PartnerTransactionTypes.OpeningAp, "期初应付（增加应付）", PartnerTransactionTypes.DirectionIncrease),
                new(PartnerTransactionTypes.ManualAdjustment, "手工调增应付", PartnerTransactionTypes.DirectionIncrease),
                new(PartnerTransactionTypes.ManualAdjustment, "手工调减应付", PartnerTransactionTypes.DirectionDecrease)
            ]
        };
        _selectedTxType = TxTypeOptions[0];
    }

    partial void OnPrimaryBalanceChanged(decimal value) => OnPropertyChanged(nameof(PrimaryBalanceText));
    partial void OnSecondaryBalanceChanged(decimal value) => OnPropertyChanged(nameof(SecondaryBalanceText));
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    public async Task LoadPageAsync()
    {
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            Rows.Clear();
            if (_target.Kind == PartnerKind.Customer)
            {
                var page = await _apiClient.GetCustomerTransactionsAsync(_target.PartnerId, CurrentPage, 20);
                TotalCount = page.Total;
                foreach (var tx in page.List ?? [])
                {
                    var inc = string.Equals(tx.Direction, CustomerTransactionTypes.DirectionIncrease, StringComparison.OrdinalIgnoreCase);
                    Rows.Add(new PartnerLedgerRowVm(
                        BeijingTime.FormatDate(tx.Time),
                        CustomerTransactionTypes.Label(tx.TransactionType, tx.Type),
                        inc ? "增加应收" : "减少应收",
                        inc,
                        string.IsNullOrWhiteSpace(tx.SourceCode) ? "—" : tx.SourceCode,
                        $"{(inc ? "+" : "-")}¥{OutboundDomainHelper.FormatMoney3(Math.Abs(tx.Amount))}",
                        string.IsNullOrWhiteSpace(tx.Status) ? "有效" : tx.Status,
                        tx.Remark ?? string.Empty,
                        tx.Annex ?? string.Empty));
                }
            }
            else
            {
                var page = _target.Kind == PartnerKind.Supplier
                    ? await _apiClient.GetSupplierTransactionsAsync(_target.PartnerId, CurrentPage, 20)
                    : await _apiClient.GetCarrierTransactionsAsync(_target.PartnerId, CurrentPage, 20);
                TotalCount = page.Total;
                PrimaryBalance = page.PayableBalance;
                SecondaryBalance = page.PrepaidBalance;
                foreach (var tx in page.List ?? [])
                {
                    var inc = string.Equals(tx.Direction, PartnerTransactionTypes.DirectionIncrease, StringComparison.OrdinalIgnoreCase);
                    Rows.Add(new PartnerLedgerRowVm(
                        BeijingTime.FormatDate(tx.Time),
                        PartnerTransactionTypes.Label(tx.TransactionType, tx.Type),
                        inc ? "增加应付" : "减少应付",
                        inc,
                        string.IsNullOrWhiteSpace(tx.SourceCode) ? (string.IsNullOrWhiteSpace(tx.Code) ? "—" : tx.Code) : tx.SourceCode,
                        $"{(inc ? "+" : "-")}¥{OutboundDomainHelper.FormatMoney3(Math.Abs(tx.Amount))}",
                        string.IsNullOrWhiteSpace(tx.Status) ? "有效" : tx.Status,
                        tx.Remark ?? string.Empty,
                        tx.Annex ?? string.Empty));
                }
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载流水失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(TotalPages));
            OnPropertyChanged(nameof(PageSummary));
            OnPropertyChanged(nameof(CanPrev));
            OnPropertyChanged(nameof(CanNext));
        }
    }

    [RelayCommand]
    private async Task AddTransactionAsync()
    {
        if (!CanAddTransaction || IsSubmitting) return;
        ErrorMessage = string.Empty;

        if (!BeijingTime.TryParseDate(TxDateText?.Trim() ?? string.Empty, out var txDate))
        {
            ErrorMessage = "业务日期格式不正确，请使用 YYYY-MM-DD。";
            return;
        }
        if (!MoneyPrecision.TryParseStrictDecimal(AmountText?.Trim() ?? string.Empty, out var amount) || amount <= 0m)
        {
            ErrorMessage = "金额必须为大于 0 的有效数字。";
            return;
        }

        var unixSec = new DateTimeOffset(txDate.Year, txDate.Month, txDate.Day, 12, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        IsSubmitting = true;
        try
        {
            if (_target.Kind == PartnerKind.Customer)
            {
                await _apiClient.AddCustomerTransactionAsync(new CustomerTransactionAddRequest
                {
                    CustomerId = _target.PartnerId,
                    Time = unixSec,
                    TransactionType = SelectedTxType.Code,
                    Direction = SelectedTxType.Direction,
                    Amount = amount,
                    IdempotencyKey = _pendingIdempotencyKey,
                    Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
                });
            }
            else if (_target.Kind == PartnerKind.Supplier)
            {
                await _apiClient.AddSupplierTransactionAsync(new SupplierTransactionAddRequest
                {
                    SupplierId = _target.PartnerId,
                    Time = unixSec,
                    TransactionType = SelectedTxType.Code,
                    Direction = SelectedTxType.Direction,
                    Amount = amount,
                    SourceCode = string.IsNullOrWhiteSpace(SourceCode) ? null : SourceCode.Trim(),
                    IdempotencyKey = _pendingIdempotencyKey,
                    Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
                });
            }
            else
            {
                await _apiClient.AddCarrierTransactionAsync(new CarrierTransactionAddRequest
                {
                    CarrierId = _target.PartnerId,
                    Time = unixSec,
                    TransactionType = SelectedTxType.Code,
                    Direction = SelectedTxType.Direction,
                    Amount = amount,
                    SourceCode = string.IsNullOrWhiteSpace(SourceCode) ? null : SourceCode.Trim(),
                    IdempotencyKey = _pendingIdempotencyKey,
                    Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim()
                });
            }

            // 成功后刷新幂等键并重置表单
            _pendingIdempotencyKey = Guid.NewGuid().ToString("N");
            AnyChanged = true;
            AmountText = string.Empty;
            SourceCode = string.Empty;
            Remark = string.Empty;
            CurrentPage = 1;
            await LoadPageAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = $"登记流水失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private Task PreviewAnnexAsync(PartnerLedgerRowVm? row)
        => row is null || !row.HasAnnex
            ? Task.CompletedTask
            : _dialogs.ShowAttachmentsAsync($"流水凭证 · {_target.PartnerName}", [row.AnnexRef]);

    [RelayCommand]
    private Task PrevPageAsync()
    {
        if (!CanPrev) return Task.CompletedTask;
        CurrentPage--;
        return LoadPageAsync();
    }

    [RelayCommand]
    private Task NextPageAsync()
    {
        if (!CanNext) return Task.CompletedTask;
        CurrentPage++;
        return LoadPageAsync();
    }

    [RelayCommand]
    private void CloseDialog() => RequestClose?.Invoke(AnyChanged);
}
