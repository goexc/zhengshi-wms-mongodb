using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Modules.Outbound;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Finance;

public sealed record AcceptancePaymentChoice(string Id, string Label);

public sealed partial class AcceptanceRedeemViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly string _idempotencyKey = Guid.NewGuid().ToString("N");

    public CustomerAcceptanceItem Item { get; }
    public ObservableCollection<AcceptancePaymentChoice> MatchingPayments { get; } = [];
    public ObservableCollection<VoucherAnnexItemVm> Attachments { get; } = [];

    [ObservableProperty] private string _redemptionDateText = BeijingTime.FormatDate(BeijingTime.Today);
    [ObservableProperty] private AcceptancePaymentChoice? _selectedPayment;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private bool _isSubmitting;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"承兑兑付核销 · {Item.BillNumber}";
    public string HeaderSummary => $"客户：{Item.CustomerName}   ｜   票号：{Item.BillNumber}   ｜   票面金额：¥{OutboundDomainHelper.FormatMoney3(Item.Amount)}";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public string AnnexSummaryText => Attachments.Count > 0 ? $"已传 {Attachments.Count} 份兑付凭证" : "暂未上传兑付回单";

    public event Action<bool>? RequestClose;

    public AcceptanceRedeemViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, CustomerAcceptanceItem item)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Item = item;
        MatchingPayments.Add(new AcceptancePaymentChoice(string.Empty, "自动新建对应回款流水（推荐）"));
        _selectedPayment = MatchingPayments[0];
    }

    public async Task InitializeAsync()
    {
        try
        {
            var page = await _apiClient.GetCustomerAcceptancePaymentsAsync(Item.CustomerId, Item.Amount, 1, 20);
            foreach (var p in page.List ?? [])
            {
                MatchingPayments.Add(new AcceptancePaymentChoice(
                    p.Id,
                    $"关联已有回款：{BeijingTime.FormatDate(p.Time)} · ¥{OutboundDomainHelper.FormatMoney3(p.Amount)} · {(string.IsNullOrWhiteSpace(p.Remark) ? p.Code : p.Remark)}"));
            }
        }
        catch { }
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task UploadAnnexAsync()
    {
        if (IsUploading) return;
        var paths = await _dialogs.PickImageFilesAsync("选择承兑兑付银行回单凭证");
        if (paths is null || paths.Count == 0) return;

        IsUploading = true;
        try
        {
            var keys = Attachments.Select(a => a.Key).ToList();
            foreach (var p in paths)
            {
                var k = await _apiClient.UploadScopedImageAsync(p, ClientConstants.AcceptanceRedemptionImageScope);
                if (!string.IsNullOrWhiteSpace(k)) keys.Add(k);
            }
            RebuildAttachments(keys);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"上传凭证失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsUploading = false;
        }
    }

    [RelayCommand]
    private void RemoveAnnex(VoucherAnnexItemVm? annex)
    {
        if (annex is null) return;
        RebuildAttachments(Attachments.Where(a => !string.Equals(a.Key, annex.Key, StringComparison.Ordinal)).Select(a => a.Key));
    }

    [RelayCommand]
    private async Task ConfirmRedeemAsync()
    {
        if (IsSubmitting) return;
        ErrorMessage = string.Empty;

        if (!BeijingTime.TryParseDate(RedemptionDateText?.Trim() ?? string.Empty, out var rDate))
        {
            ErrorMessage = "兑付日期格式不正确，请使用 YYYY-MM-DD。";
            return;
        }

        IsSubmitting = true;
        try
        {
            await _apiClient.RedeemCustomerAcceptanceAsync(new CustomerAcceptanceRedeemRequest
            {
                Id = Item.Id,
                Version = Item.Version,
                RedemptionDate = rDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                RedemptionAnnex = Attachments.Select(a => a.Key).ToList(),
                Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                IdempotencyKey = _idempotencyKey,
                TransactionId = string.IsNullOrWhiteSpace(SelectedPayment?.Id) ? null : SelectedPayment.Id
            });
            RequestClose?.Invoke(true);
        }
        catch (ApiBusinessException ex)
        {
            ErrorMessage = ex.Code == 409 ? "承兑状态已变化（版本冲突），请关闭刷新后核对。" : ApiErrorFormatter.Format(ex);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"兑付失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsSubmitting = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsSubmitting) RequestClose?.Invoke(false);
    }

    private void RebuildAttachments(IEnumerable<string> keys)
    {
        var list = keys.Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        Attachments.Clear();
        for (var i = 0; i < list.Count; i++)
        {
            var fn = Path.GetFileName(list[i].Split('?', '#')[0]);
            Attachments.Add(new VoucherAnnexItemVm(i, list[i], string.IsNullOrWhiteSpace(fn) ? $"回单{i + 1}" : fn, list, Item.BillNumber));
        }
        OnPropertyChanged(nameof(AnnexSummaryText));
    }
}
