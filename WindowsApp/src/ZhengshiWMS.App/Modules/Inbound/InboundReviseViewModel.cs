using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Controls;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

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
    public bool IsUnpriced => Price <= 0m;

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

    partial void OnPriceChanged(decimal value)
    {
        if (!_syncing)
        {
            _syncing = true;
            HasInvalidPrice = false;
            PriceText = value.ToString("0.###", CultureInfo.InvariantCulture);
            _syncing = false;
        }
        Notify();
    }

    partial void OnPriceTextChanged(string value)
    {
        if (_syncing) return;
        _syncing = true;
        var trimmed = value?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            HasInvalidPrice = false;
            Price = 0m;
        }
        else if (MoneyPrecision.TryParseStrictDecimal(trimmed, out var parsed))
        {
            HasInvalidPrice = false;
            Price = parsed;
        }
        else
        {
            HasInvalidPrice = true;
        }
        _syncing = false;
        Notify();
    }

    partial void OnTaxIncludedChanged(bool value) => Notify();

    private void Notify()
    {
        OnPropertyChanged(nameof(LineAmount));
        OnPropertyChanged(nameof(LineAmountText));
        OnPropertyChanged(nameof(IsUnpriced));
        _onChanged();
    }
}

/// <summary>
/// 已核验入库单调价与计税修正 ViewModel（1:1 对齐 web/src/views/inbound/receipt/components/Revise.vue）。
/// </summary>
public sealed partial class InboundReviseViewModel : ObservableObject
{
    private readonly IInboundApiClient _apiClient;

    public InboundReceiptItem Receipt { get; }
    public ObservableCollection<InboundReviseLineVm> Lines { get; } = [];

    [ObservableProperty] private bool _headerTaxIncluded;
    [ObservableProperty] private string _reason = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"调价与计税修正 · {Receipt.Code}";
    public bool IsReturn => InboundDomainHelper.IsReturnType(Receipt.Type);
    public string AlertText => IsReturn
        ? "调价会同步更新退货入库金额与开票池，并按差额自动生成客户应收调差流水（保留原入库日期）。"
        : "调价会同步更新入库金额与进项开票池，并按差额自动生成供应商应付调差流水（历史旧批次老单仅更新开票池不补发历史应付）。";

    public decimal TotalAmount => Lines.Sum(l => l.LineAmount);
    public decimal TaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalAmount)}";
    public string TaxableAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TaxableAmount)}";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public event Action? SavedSucceeded;

    public InboundReviseViewModel(IInboundApiClient apiClient, InboundReceiptItem receipt)
    {
        _apiClient = apiClient;
        Receipt = receipt;
        _headerTaxIncluded = !string.Equals(receipt.TaxMode, TaxModes.Excluded, StringComparison.Ordinal);

        foreach (var item in InboundDomainHelper.SortedMaterials(receipt))
        {
            Lines.Add(new InboundReviseLineVm(item, Recalculate));
        }
    }

    partial void OnHeaderTaxIncludedChanged(bool value)
    {
        foreach (var line in Lines)
        {
            line.TaxIncluded = value;
        }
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

    public async Task<IReadOnlyList<PriceHistoryTagItem>> LoadLinePriceHistoryAsync(
        InboundReviseLineVm? line,
        CancellationToken ct = default)
    {
        if (line is null)
        {
            return [];
        }
        var hasPartner = IsReturn ? !string.IsNullOrWhiteSpace(Receipt.CustomerId) : !string.IsNullOrWhiteSpace(Receipt.SupplierId);
        if (!hasPartner)
        {
            return [];
        }
        var list = await _apiClient.GetInboundPriceHistoryAsync(
            Receipt.Type,
            line.MaterialId,
            IsReturn ? null : Receipt.SupplierId,
            IsReturn ? Receipt.CustomerId : null,
            ct);
        return list.Select(PriceHistoryTagItem.FromInboundPrice).ToList();
    }

    public void ApplyHistoricalPrice(InboundReviseLineVm? line, PriceHistoryTagItem? tag)
    {
        if (IsSaving || line is null || tag is null) return;
        line.SetPrice(tag.Price);
    }

    [RelayCommand]
    public async Task SubmitAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        if (Lines.Count == 0)
        {
            ErrorMessage = "没有可调价的物料明细。";
            return;
        }
        for (var i = 0; i < Lines.Count; i++)
        {
            if (Lines[i].HasInvalidPrice)
            {
                ErrorMessage = $"第 {i + 1} 行「{Lines[i].Name}」单价格式无效（仅支持非负数字）。";
                return;
            }
            if (Lines[i].Price < 0m)
            {
                ErrorMessage = $"第 {i + 1} 行「{Lines[i].Name}」单价不能小于 0。";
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
            SavedSucceeded?.Invoke();
        }
        catch (ApiTransportException ex)
        {
            ErrorMessage = $"{ex.Message} 请先刷新入库列表核对调价结果，切勿盲目重复提交。";
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsSaving = false;
        }
    }
}
