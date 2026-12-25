using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Plan;

public sealed partial class PlanEditorViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly PlanItem? _editing;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _planType = PlanTypes.Purchase;
    [ObservableProperty] private string _selectedSupplierId = string.Empty;
    [ObservableProperty] private string _selectedCustomerId = string.Empty;
    [ObservableProperty] private string _selectedMaterialId = string.Empty;
    [ObservableProperty] private string _selectedMaterialSummary = "尚未选择物料";
    [ObservableProperty] private string _quantityText = "1";
    [ObservableProperty] private string _deadline;

    public ObservableCollection<SupplierItem> Suppliers { get; } = [];
    public ObservableCollection<CustomerItem> Customers { get; } = [];
    public IReadOnlyList<string> PlanTypeOptions { get; } = PlanTypes.All;

    public bool IsCreate => _editing is null;
    public bool IsEdit => _editing is not null;
    public bool IsPurchasePlan => string.Equals(PlanType, PlanTypes.Purchase, StringComparison.Ordinal);
    public bool IsProductionPlan => string.Equals(PlanType, PlanTypes.Production, StringComparison.Ordinal);
    public string WindowTitle => IsCreate ? "新增执行计划" : $"编辑计划 · {_editing!.Type}";
    public string EditReadonlySummary => _editing is null
        ? string.Empty
        : $"{_editing.Type} ｜ 物料：{_editing.MaterialName}（{_editing.MaterialModel}） ｜ " +
          (!string.IsNullOrWhiteSpace(_editing.SupplierName)
              ? $"供应商：{_editing.SupplierName}"
              : $"客户：{_editing.CustomerName}");

    public event Action<bool>? CloseRequested;

    public PlanEditorViewModel(IWmsApiClient apiClient, IDialogService dialogs, PlanItem? editingPlan)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _editing = editingPlan;

        if (_editing is not null)
        {
            _planType = _editing.Type;
            _selectedSupplierId = _editing.SupplierId;
            _selectedCustomerId = _editing.CustomerId;
            _selectedMaterialId = _editing.MaterialId;
            _selectedMaterialSummary = $"{_editing.MaterialName}（型号：{_editing.MaterialModel} ｜ 单位：{_editing.MaterialUnit}）";
            _quantityText = _editing.MaterialQuantity.ToString("0.###", CultureInfo.InvariantCulture);
            _deadline = _editing.Deadline > 0 ? BeijingTime.FormatDate(_editing.Deadline) : BeijingTime.FormatDate(BeijingTime.Today);
        }
        else
        {
            _deadline = BeijingTime.FormatDate(BeijingTime.Today);
        }
    }

    partial void OnPlanTypeChanged(string value)
    {
        if (IsPurchasePlan)
        {
            SelectedCustomerId = string.Empty;
        }
        else
        {
            SelectedSupplierId = string.Empty;
        }
        OnPropertyChanged(nameof(IsPurchasePlan));
        OnPropertyChanged(nameof(IsProductionPlan));
    }

    public async Task InitializeAsync()
    {
        if (IsEdit) return;
        IsBusy = true;
        try
        {
            var supTask = _apiClient.GetSuppliersAsync();
            var cusTask = _apiClient.GetCustomersAsync();
            await Task.WhenAll(supTask, cusTask);

            Suppliers.Clear();
            foreach (var s in await supTask) Suppliers.Add(s);

            Customers.Clear();
            foreach (var c in await cusTask) Customers.Add(c);
        }
        catch (Exception ex)
        {
            ErrorMessage = $"加载往来单位列表失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void PickMaterial()
    {
        if (IsEdit) return;
        var picked = _dialogs.PickMaterials();
        if (picked is { Count: > 0 })
        {
            var m = picked[0];
            SelectedMaterialId = m.Id;
            SelectedMaterialSummary = $"{m.Name}（型号：{m.Model} ｜ 规格：{m.Specification} ｜ 单位：{m.Unit}）";
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;

        if (!MoneyPrecision.TryParseStrictDecimal(QuantityText, out var quantity) || quantity <= 0m)
        {
            ErrorMessage = "计划数量必须为大于 0 的有效数字（禁止逗号等非法字符）";
            return;
        }
        quantity = Math.Round(quantity, 3, MidpointRounding.AwayFromZero);

        IsBusy = true;
        try
        {
            if (IsCreate)
            {
                var req = new PlanAddRequest
                {
                    Type = PlanType,
                    SupplierId = IsPurchasePlan && !string.IsNullOrWhiteSpace(SelectedSupplierId) ? SelectedSupplierId.Trim() : null,
                    CustomerId = IsProductionPlan && !string.IsNullOrWhiteSpace(SelectedCustomerId) ? SelectedCustomerId.Trim() : null,
                    MaterialId = SelectedMaterialId.Trim(),
                    MaterialQuantity = quantity,
                    Deadline = Deadline.Trim()
                };
                var err = MaterialQuoteCalculator.ValidatePlanAdd(req);
                if (err is not null)
                {
                    ErrorMessage = err;
                    return;
                }
                await _apiClient.AddPlanAsync(req);
            }
            else
            {
                var req = new PlanUpdateRequest
                {
                    Id = _editing!.Id,
                    MaterialQuantity = quantity,
                    Deadline = Deadline.Trim()
                };
                var err = MaterialQuoteCalculator.ValidatePlanUpdate(req);
                if (err is not null)
                {
                    ErrorMessage = err;
                    return;
                }
                await _apiClient.UpdatePlanAsync(req);
            }
            CloseRequested?.Invoke(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = ApiErrorFormatter.Format(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (IsBusy) return;
        CloseRequested?.Invoke(false);
    }
}
