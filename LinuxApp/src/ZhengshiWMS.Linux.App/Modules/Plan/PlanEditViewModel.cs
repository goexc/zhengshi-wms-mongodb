using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Plan;

public sealed partial class PlanEditViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly PlanItem? _editing;

    public bool IsEdit => _editing is not null && !string.IsNullOrWhiteSpace(_editing.Id);
    public IReadOnlyList<string> TypeOptions { get; } = PlanTypes.All;
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public ObservableCollection<SupplierItem> Suppliers { get; } = [];

    [ObservableProperty] private string _selectedType = PlanTypes.Purchase;
    [ObservableProperty] private CustomerItem? _selectedCustomer;
    [ObservableProperty] private SupplierItem? _selectedSupplier;
    [ObservableProperty] private string _materialId = string.Empty;
    [ObservableProperty] private string _materialDisplay = "尚未选择物料";
    [ObservableProperty] private string _quantityText = string.Empty;
    [ObservableProperty] private string _deadlineText = BeijingTime.FormatDate(BeijingTime.Today.AddDays(7));
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => IsEdit ? $"编辑计划 · {_editing!.MaterialModel}" : "新增采购 / 生产计划";
    public bool IsPurchase => string.Equals(SelectedType, PlanTypes.Purchase, StringComparison.Ordinal);
    public bool IsProduction => !IsPurchase;
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public event Action<bool>? RequestClose;

    public PlanEditViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, PlanItem? editing = null)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _editing = editing;
        if (editing is not null)
        {
            _selectedType = string.IsNullOrWhiteSpace(editing.Type) ? PlanTypes.Purchase : editing.Type;
            _materialId = editing.MaterialId;
            _materialDisplay = $"{editing.MaterialModel} · {editing.MaterialName} ({editing.MaterialUnit})";
            _quantityText = OutboundDomainHelper.FormatQty(editing.MaterialQuantity);
            if (editing.Deadline > 0) _deadlineText = BeijingTime.FormatDate(editing.Deadline);
        }
    }

    public async Task InitializeAsync()
    {
        if (IsEdit) return;
        try
        {
            var supTask = _apiClient.GetSuppliersAsync();
            var cusTask = _apiClient.GetCustomersAsync();
            await Task.WhenAll(supTask, cusTask);
            foreach (var s in await supTask) Suppliers.Add(s);
            foreach (var c in await cusTask) Customers.Add(c);
        }
        catch { }
    }

    partial void OnSelectedTypeChanged(string value) { OnPropertyChanged(nameof(IsPurchase)); OnPropertyChanged(nameof(IsProduction)); }
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task PickMaterialAsync()
    {
        if (IsEdit) return;
        var picked = await _dialogs.PickMaterialsAsync();
        var m = picked?.FirstOrDefault();
        if (m is null) return;
        MaterialId = m.Id;
        MaterialDisplay = $"{m.Model} · {m.Name} ({m.Unit})";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        if (!MoneyPrecision.TryParseStrictDecimal(QuantityText?.Trim() ?? string.Empty, out var qty) || qty <= 0m)
        {
            ErrorMessage = "计划数量必须为大于 0 的有效数字。";
            return;
        }
        if (!BeijingTime.TryParseDate(DeadlineText?.Trim() ?? string.Empty, out var deadline))
        {
            ErrorMessage = "截止日期请使用 YYYY-MM-DD 格式。";
            return;
        }
        var dateStr = deadline.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        IsSaving = true;
        try
        {
            if (IsEdit && _editing is not null)
            {
                await _apiClient.UpdatePlanAsync(new PlanUpdateRequest { Id = _editing.Id, MaterialQuantity = qty, Deadline = dateStr });
            }
            else
            {
                if (string.IsNullOrWhiteSpace(MaterialId)) { ErrorMessage = "请先选择物料。"; IsSaving = false; return; }
                await _apiClient.AddPlanAsync(new PlanAddRequest
                {
                    Type = SelectedType,
                    SupplierId = IsPurchase ? SelectedSupplier?.Id : null,
                    CustomerId = IsProduction ? SelectedCustomer?.Id : null,
                    MaterialId = MaterialId,
                    MaterialQuantity = qty,
                    Deadline = dateStr
                });
            }
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) { ErrorMessage = $"保存计划失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() { if (!IsSaving) RequestClose?.Invoke(false); }
}
