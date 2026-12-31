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

/// <summary>
/// 已核验入库单原单号完整修正弹窗 ViewModel（保留原单号与时间线，校验 revision_no 与必填修正原因）。
/// </summary>
public sealed partial class InboundCorrectViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;

    public InboundReceiptItem Receipt { get; }
    public IReadOnlyList<string> TypeOptions { get; } = InboundTypes.Creatable;
    public ObservableCollection<SupplierItem> Suppliers { get; } = [];
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<OperatingEntityOption> OperatingEntities { get; } = [];
    public ObservableCollection<CarrierItem> Carriers { get; } = [];
    public ObservableCollection<InboundFastLineVm> Lines { get; } = [];

    [ObservableProperty] private string _selectedType;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private OperatingEntityOption? _selectedOperatingEntity;
    [ObservableProperty] private CarrierItem? _selectedCarrier;
    [ObservableProperty] private string _receivingDateText;
    [ObservableProperty] private bool _headerTaxIncluded;
    [ObservableProperty] private string _carrierCostText;
    [ObservableProperty] private string _otherCostText;
    [ObservableProperty] private string _remark;
    [ObservableProperty] private string _reason = string.Empty;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"原单号修正入库单 · {Receipt.Code}";
    public bool IsReturn => InboundDomainHelper.IsReturnType(SelectedType);
    public bool IsSupplierMode => !IsReturn;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public decimal TotalAmount => Lines.Sum(l => l.LineAmount);
    public decimal TaxableAmount => Lines.Where(l => l.TaxIncluded).Sum(l => l.LineAmount);
    public string TotalAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TotalAmount)}";
    public string TaxableAmountText => $"¥{OutboundDomainHelper.FormatMoney3(TaxableAmount)}";

    public event Action<bool>? RequestClose;

    public InboundCorrectViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, InboundReceiptItem receipt)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Receipt = receipt;

        _selectedType = InboundTypes.Creatable.Contains(receipt.Type, StringComparer.Ordinal) ? receipt.Type : InboundTypes.Purchase;
        _receivingDateText = receipt.ReceivingDate > 0
            ? BeijingTime.FormatDate(receipt.ReceivingDate)
            : BeijingTime.FormatDate(BeijingTime.Today);
        _headerTaxIncluded = !string.Equals(receipt.TaxMode, TaxModes.Excluded, StringComparison.Ordinal);
        _carrierCostText = receipt.CarrierCost > 0m ? receipt.CarrierCost.ToString("0.###", CultureInfo.InvariantCulture) : "0";
        _otherCostText = receipt.OtherCost > 0m ? receipt.OtherCost.ToString("0.###", CultureInfo.InvariantCulture) : "0";
        _remark = receipt.Remark ?? string.Empty;

        foreach (var m in InboundDomainHelper.SortedMaterials(receipt))
        {
            var inc = TaxModes.IsExplicitDocumentMode(m.TaxMode)
                ? string.Equals(m.TaxMode, TaxModes.Included, StringComparison.Ordinal)
                : _headerTaxIncluded;
            Lines.Add(new InboundFastLineVm(m.Id, m.Name, m.Model, m.Specification, m.Unit, m.EffectiveQuantity, m.Price, inc, NotifyTotals));
        }
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        try
        {
            var supTask = _apiClient.GetSuppliersAsync();
            var cusTask = _apiClient.GetCustomersAsync();
            var entTask = _apiClient.GetOperatingEntityOptionsAsync("all");
            var carTask = _apiClient.GetCarriersAsync(page: 1, size: 100);
            await Task.WhenAll(supTask, cusTask, entTask, carTask);

            Suppliers.Clear();
            foreach (var s in await supTask) Suppliers.Add(s);
            SelectedSupplier = Suppliers.FirstOrDefault(s => string.Equals(s.Id, Receipt.SupplierId, StringComparison.Ordinal));

            Customers.Clear();
            foreach (var c in await cusTask) Customers.Add(c);
            SelectedCustomer = Customers.FirstOrDefault(c => string.Equals(c.Id, Receipt.CustomerId, StringComparison.Ordinal));

            OperatingEntities.Clear();
            foreach (var e in await entTask) OperatingEntities.Add(e);
            SelectedOperatingEntity = OperatingEntities.FirstOrDefault(e => string.Equals(e.Id, Receipt.OperatingEntityId, StringComparison.Ordinal))
                                      ?? OperatingEntities.FirstOrDefault();

            Carriers.Clear();
            Carriers.Add(new CarrierItem { Id = string.Empty, Name = "无承运商" });
            foreach (var c in (await carTask).List ?? []) Carriers.Add(c);
            SelectedCarrier = Carriers.FirstOrDefault(c => string.Equals(c.Id, Receipt.CarrierId, StringComparison.Ordinal)) ?? Carriers[0];
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载基础资料失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnSelectedTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsReturn));
        OnPropertyChanged(nameof(IsSupplierMode));
    }

    partial void OnHeaderTaxIncludedChanged(bool value)
    {
        foreach (var l in Lines) l.TaxIncluded = value;
        NotifyTotals();
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task PickMaterialsAsync()
    {
        var existing = Lines.Select(l => l.MaterialId).ToHashSet(StringComparer.Ordinal);
        var picked = await _dialogs.PickMaterialsAsync(existing);
        if (picked is null || picked.Count == 0) return;

        foreach (var m in picked)
        {
            if (Lines.Any(l => string.Equals(l.MaterialId, m.Id, StringComparison.Ordinal))) continue;
            // 新加行严禁默认数量为 1
            Lines.Add(new InboundFastLineVm(m.Id, m.Name, m.Model, m.Specification, m.Unit, null, 0m, HeaderTaxIncluded, NotifyTotals));
        }
        NotifyTotals();
    }

    [RelayCommand]
    private void RemoveLine(InboundFastLineVm? line)
    {
        if (line is null) return;
        Lines.Remove(line);
        NotifyTotals();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(Reason))
        {
            ErrorMessage = "原单修正必须填写修正原因（将记入审计追踪）。";
            return;
        }
        if (IsSupplierMode && SelectedSupplier is null)
        {
            ErrorMessage = "请选择供应商。";
            return;
        }
        if (IsReturn && SelectedCustomer is null)
        {
            ErrorMessage = "请选择退货客户。";
            return;
        }
        if (!BeijingTime.TryParseDate(ReceivingDateText?.Trim() ?? string.Empty, out var recDate))
        {
            ErrorMessage = "入库日期格式不正确，请使用 YYYY-MM-DD。";
            return;
        }
        if (!TryParseNonNegative(CarrierCostText, out var carrierCost)
            || !TryParseNonNegative(OtherCostText, out var otherCost))
        {
            ErrorMessage = "运费及其他费用必须为非负数字。";
            return;
        }
        if (Lines.Count == 0)
        {
            ErrorMessage = "至少保留 1 条入库物料明细。";
            return;
        }
        foreach (var l in Lines)
        {
            if (l.HasInvalidQuantity || !l.Quantity.HasValue || l.Quantity.Value <= 0m)
            {
                ErrorMessage = $"物料「{l.TitleDisplay}」的数量必须大于 0。";
                return;
            }
            if (l.HasInvalidPrice || l.Price < 0m)
            {
                ErrorMessage = $"物料「{l.TitleDisplay}」的单价必须为非负数字。";
                return;
            }
        }

        IsSaving = true;
        try
        {
            await _apiClient.CorrectInboundReceiptAsync(new InboundReceiptCorrectRequest
            {
                Id = Receipt.Id,
                RevisionNo = Receipt.RevisionNo,
                Type = SelectedType,
                SupplierId = IsSupplierMode ? SelectedSupplier?.Id : null,
                CustomerId = IsReturn ? SelectedCustomer?.Id : null,
                OperatingEntityId = SelectedOperatingEntity?.Id,
                ReceivingDate = recDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                TaxMode = HeaderTaxIncluded ? TaxModes.Included : TaxModes.Excluded,
                CarrierId = string.IsNullOrWhiteSpace(SelectedCarrier?.Id) ? null : SelectedCarrier.Id,
                CarrierCost = carrierCost,
                OtherCost = otherCost,
                Annex = Receipt.Annex?.ToList(),
                Remark = Remark?.Trim() ?? string.Empty,
                Reason = Reason.Trim(),
                Materials = Lines.Select(l => new InboundPricedMaterial
                {
                    MaterialId = l.MaterialId,
                    Quantity = l.Quantity!.Value,
                    Price = l.Price,
                    TaxMode = l.TaxIncluded ? TaxModes.Included : TaxModes.Excluded
                }).ToList()
            });
            RequestClose?.Invoke(true);
        }
        catch (ApiBusinessException ex)
        {
            ErrorMessage = ex.Code == 409 ? "单据已被他人修改（版本冲突），请关闭后刷新重进。" : ApiErrorFormatter.Format(ex);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"原单修正失败：{ApiErrorFormatter.Format(ex)}";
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

    private void NotifyTotals()
    {
        OnPropertyChanged(nameof(TotalAmount));
        OnPropertyChanged(nameof(TaxableAmount));
        OnPropertyChanged(nameof(TotalAmountText));
        OnPropertyChanged(nameof(TaxableAmountText));
    }

    private static bool TryParseNonNegative(string? text, out decimal result)
    {
        var t = (text ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(t)) { result = 0m; return true; }
        return MoneyPrecision.TryParseStrictDecimal(t, out result) && result >= 0m;
    }
}
