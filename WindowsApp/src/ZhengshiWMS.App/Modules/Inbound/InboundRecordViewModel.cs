using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

public sealed record LegacyReceiveLineRow(
    int Index,
    string Name,
    string Model,
    string QuantityText,
    string PriceText,
    string AmountText,
    string WarehouseLocation,
    string Status);

public sealed class LegacyReceiveRecordCardVm
{
    public string HeaderTitle { get; }
    public string MetaLine { get; }
    public string CostLine { get; }
    public bool ShowCostLine { get; }
    public string RemarkDisplay { get; }
    public IReadOnlyList<LegacyReceiveLineRow> Materials { get; }

    public LegacyReceiveRecordCardVm(int idx, InboundReceivedRecord record, bool canViewPrice)
    {
        HeaderTitle = $"历史批次入库记录 ({idx + 1}) · {record.Code}";
        var dateText = BeijingTime.FormatDate(record.ReceivingDate);
        var carrier = string.IsNullOrWhiteSpace(record.CarrierName) ? "—" : record.CarrierName;
        var creator = string.IsNullOrWhiteSpace(record.CreatorName) ? "—" : record.CreatorName;
        MetaLine = $"批次入库日期：{dateText}   ｜   承运商：{carrier}   ｜   操作人：{creator}";
        ShowCostLine = canViewPrice;
        CostLine = canViewPrice
            ? $"运费：¥{OutboundDomainHelper.FormatMoney3(record.CarrierCost)}   ｜   其他费用：¥{OutboundDomainHelper.FormatMoney3(record.OtherCost)}   ｜   批次入库金额：¥{OutboundDomainHelper.FormatMoney3(record.TotalAmount)}"
            : string.Empty;
        RemarkDisplay = string.IsNullOrWhiteSpace(record.Remark) ? "备注：—" : $"备注：{record.Remark}";

        Materials = (record.Materials ?? [])
            .OrderBy(m => m.Index)
            .Select(m => new LegacyReceiveLineRow(
                m.Index,
                m.Name,
                m.Model,
                $"{OutboundDomainHelper.FormatQty(m.ActualQuantity)} {m.Unit}".Trim(),
                canViewPrice ? OutboundDomainHelper.FormatMoney3(m.Price) : string.Empty,
                canViewPrice ? OutboundDomainHelper.FormatMoney3(m.Price * m.ActualQuantity) : string.Empty,
                m.WarehouseLocationDisplay,
                m.Status))
            .ToList();
    }
}

/// <summary>
/// 历史分批收货记录只读追溯 ViewModel（兼容旧版多批次老单，严格执行价格隔离）。
/// </summary>
public sealed partial class InboundRecordViewModel : ObservableObject
{
    private readonly IInboundApiClient _apiClient;

    public InboundReceiptItem Receipt { get; }
    public bool CanViewPrice { get; }
    public ObservableCollection<LegacyReceiveRecordCardVm> Records { get; } = [];

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"历史分批入库记录（只读）· {Receipt.Code}";
    public string HeaderSummary => $"入库单号：{Receipt.Code}   ｜   类型：{Receipt.Type}   ｜   状态：{Receipt.Status}   ｜   往来单位：{Receipt.PartnerDisplayName}";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsEmpty => !IsLoading && Records.Count == 0 && !HasError;

    public InboundRecordViewModel(IInboundApiClient apiClient, InboundReceiptItem receipt, bool canViewPrice)
    {
        _apiClient = apiClient;
        Receipt = receipt;
        CanViewPrice = canViewPrice;
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            var data = await _apiClient.GetInboundReceivedRecordsAsync(Receipt.Id);
            Records.Clear();
            for (var i = 0; i < data.Count; i++)
            {
                Records.Add(new LegacyReceiveRecordCardVm(i, data[i], CanViewPrice));
            }
            OnPropertyChanged(nameof(IsEmpty));
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载历史批次记录失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    partial void OnErrorMessageChanged(string value)
    {
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(IsEmpty));
    }
}
