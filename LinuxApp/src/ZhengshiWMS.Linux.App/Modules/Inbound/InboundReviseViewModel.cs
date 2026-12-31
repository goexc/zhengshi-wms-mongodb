using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Inbound;

public sealed partial class InboundReviseLineVm : ObservableObject
{
    private readonly Action _onChanged;
    private bool _syncing;

    public int Index { get; }
    public string MaterialId { get; }
    public string Name { get; }
    public string Model { get; }
    public string Unit { get; }
    public decimal Quantity { get; }

    [ObservableProperty] private decimal _price;
    [ObservableProperty] private string _priceText = string.Empty;
    [ObservableProperty] private bool _taxIncluded = true;

    public bool HasInvalidPrice { get; private set; }
    public string QuantityDisplay => $"{OutboundDomainHelper.FormatQty(Quantity)} {Unit}".Trim();
    public decimal LineAmount => Quantity * Price;
    public string LineAmountText => $"¥{OutboundDomainHelper.FormatMoney3(LineAmount)}";

    public InboundReviseLineVm(InboundMaterialItem item, Action onChanged)
    {
        Index = item.Index;
        MaterialId = item.Id;
        Name = item.Name;
        Model = item.Model;
        Unit = item.Unit;
        Quantity = item.EffectiveQuantity;
        _onChanged = onChanged;

        _syncing = true;
        _price = item.Price;
        _priceText = item.Price > 0m ? item.Price.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
        _taxIncluded = !string.Equals(item.TaxMode, TaxModes.Excluded, StringComparison.Ordinal);
        _syncing = false;
    }

    public void SetPrice(decimal newPrice)
    {
        _syncing = true;
        HasInvalidPrice = false;
        Price = newPrice;
        PriceText = newPrice.ToString("0.###", CultureInfo.InvariantCulture);
        _syncing = false;
        Notify();
    }

    partial void OnPriceTextChanged(string value)
    {
        if (_syncing) return;
        _syncing = true;
        var t = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(t)) { HasInvalidPrice = false; Price = 0m; }
        else if (MoneyPrecision.TryParseStrictDecimal(t, out var p)) { HasInvalidPrice = false; Price = p; }
        else { HasInvalidPrice = true; }
        _syncing = false;
        Notify();
    }

    partial void OnTaxIncludedChanged(bool value) => Notify();

    private void Notify()
    {
        OnPropertyChanged(nameof(LineAmount));
        OnPropertyChanged(nameof(LineAmountText));
        _onChanged();
    }
}

public sealed partial class InboundReviseViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;

    public InboundReceiptItem Receipt { get; }
    public ObservableCollection<InboundReviseLineVm> Lines { get; } = [];

    [ObservableProperty] private bool _headerTaxIncluded;
    [ObservableProperty] private string _reason = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"入库单调价与计税修正 · {Receipt.Code}";
    public bool IsReturn => InboundDomainHelper.IsReturnType(Receipt.Type);
    public string AlertText => IsReturn
        ? "调价会同步更新退货入库金额与开票池，并按差额自动生成客户应收调差流水（保留原入库日期）。"
        : "调价会同步更新入库金额与进项开票池，并按差额自动生成供应商应付调差流水。";

    public decimal TotalAmount => Lines.Sum(l => l.LineAmount);
    public decimal TaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalAmount)}";
    public string TaxableAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TaxableAmount)}";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public event Action<bool>? RequestClose;

    public InboundReviseViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, InboundReceiptItem receipt)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Receipt = receipt;
        _headerTaxIncluded = !string.Equals(receipt.TaxMode, TaxModes.Excluded, StringComparison.Ordinal);

        foreach (var item in InboundDomainHelper.SortedMaterials(receipt))
        {
            Lines.Add(new InboundReviseLineVm(item, Recalculate));
        }
    }

    partial void OnHeaderTaxIncludedChanged(bool value)
    {
        foreach (var l in Lines) l.TaxIncluded = value;
        Recalculate();
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void Recalculate()
    {
        OnPropertyChanged(nameof(TotalAmount));
        OnPropertyChanged(nameof(TaxableAmount));
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(TaxableAmountText));
    }

    [RelayCommand]
    private async Task QueryPriceHistoryAsync(InboundReviseLineVm? line)
    {
        if (line is null) return;
        try
        {
            var hist = await _apiClient.GetInboundPriceHistoryAsync(
                Receipt.Type,
                line.MaterialId,
                !IsReturn ? Receipt.SupplierId : null,
                IsReturn ? Receipt.CustomerId : null);
            if (hist.Count == 0)
            {
                await _dialogs.ShowInfoAsync("无历史价记录", $"物料「{line.Model}」暂无历史入库单价。");
                return;
            }
            var top = hist[0];
            var summary = string.Join("\n", hist.Take(6).Select(h =>
                $"• ¥{OutboundDomainHelper.FormatUnitPrice(h.Price)}（{TaxModes.Label(h.TaxMode)}） · {BeijingTime.FormatDate(h.Since)}"));
            if (await _dialogs.ConfirmAsync($"历史入库单价 · {line.Model}", $"{summary}\n\n是否采用最新历史价 ¥{OutboundDomainHelper.FormatUnitPrice(top.Price)}？"))
            {
                line.SetPrice(top.Price);
            }
        }
        catch (Exception ex)
        {
            await _dialogs.ShowErrorAsync("查询历史价失败", ApiErrorFormatter.Format(ex));
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        foreach (var l in Lines)
        {
            if (l.HasInvalidPrice || l.Price < 0m)
            {
                ErrorMessage = $"物料「{l.Model}」的单价必须为非负有效数字。";
                return;
            }
        }

        IsSaving = true;
        try
        {
            await _apiClient.ReviseInboundReceiptAsync(new InboundReceiptReviseRequest
            {
                Id = Receipt.Id,
                RevisionNo = Receipt.RevisionNo,
                TaxMode = HeaderTaxIncluded ? TaxModes.Included : TaxModes.Excluded,
                Reason = string.IsNullOrWhiteSpace(Reason) ? null : Reason.Trim(),
                Materials = Lines.Select(l => new InboundReviseMaterial
                {
                    Index = l.Index,
                    Id = l.MaterialId,
                    Price = l.Price,
                    TaxMode = l.TaxIncluded ? TaxModes.Included : TaxModes.Excluded
                }).ToList()
            });
            RequestClose?.Invoke(true);
        }
        catch (ApiBusinessException ex)
        {
            ErrorMessage = ex.Code == 409 ? "单据已被他人修改（版本冲突），请关闭后刷新列表重进。" : ApiErrorFormatter.Format(ex);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"调价保存失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsSaving) RequestClose?.Invoke(false);
    }
}
