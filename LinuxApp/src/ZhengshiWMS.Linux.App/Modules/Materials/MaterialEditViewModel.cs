using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.Linux.App.Modules.Materials;

public sealed partial class MaterialEditViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly MaterialItem? _editing;

    public bool IsEdit => _editing is not null && !string.IsNullOrWhiteSpace(_editing.Id);

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _model = string.Empty;
    [ObservableProperty] private string _specification = string.Empty;
    [ObservableProperty] private string _material = string.Empty;
    [ObservableProperty] private string _surfaceTreatment = string.Empty;
    [ObservableProperty] private string _strengthGrade = string.Empty;
    [ObservableProperty] private string _unit = "件";
    [ObservableProperty] private string _priceText = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => IsEdit ? $"编辑物料 · {_editing!.Model}" : "新增物料档案";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public event Action<bool>? RequestClose;

    public MaterialEditViewModel(IWmsApiClient apiClient, MaterialItem? editing = null)
    {
        _apiClient = apiClient;
        _editing = editing;
        if (editing is not null)
        {
            _name = editing.Name;
            _model = editing.Model;
            _specification = editing.Specification;
            _material = editing.Material;
            _surfaceTreatment = editing.SurfaceTreatment;
            _strengthGrade = editing.StrengthGrade;
            _unit = string.IsNullOrWhiteSpace(editing.Unit) ? "件" : editing.Unit;
            _remark = editing.Remark;
        }
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        ErrorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(Name)) { ErrorMessage = "物料名称不能为空。"; return; }
        if (string.IsNullOrWhiteSpace(Model)) { ErrorMessage = "产品型号不能为空。"; return; }

        decimal? price = null;
        if (!string.IsNullOrWhiteSpace(PriceText))
        {
            if (!MoneyPrecision.TryParseStrictDecimal(PriceText.Trim(), out var parsed) || parsed < 0m)
            {
                ErrorMessage = "参考单价必须为非负有效数字。";
                return;
            }
            price = parsed;
        }

        IsSaving = true;
        try
        {
            var req = new MaterialSaveRequest
            {
                Id = _editing?.Id,
                Name = Name.Trim(),
                Model = Model.Trim(),
                Specification = string.IsNullOrWhiteSpace(Specification) ? null : Specification.Trim(),
                Material = string.IsNullOrWhiteSpace(Material) ? null : Material.Trim(),
                SurfaceTreatment = string.IsNullOrWhiteSpace(SurfaceTreatment) ? null : SurfaceTreatment.Trim(),
                StrengthGrade = string.IsNullOrWhiteSpace(StrengthGrade) ? null : StrengthGrade.Trim(),
                Unit = string.IsNullOrWhiteSpace(Unit) ? "件" : Unit.Trim(),
                Quantity = _editing?.Quantity ?? 0m,
                Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
                Price = price
            };
            if (IsEdit) await _apiClient.UpdateMaterialAsync(req);
            else await _apiClient.AddMaterialAsync(req);
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) { ErrorMessage = $"保存物料失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() { if (!IsSaving) RequestClose?.Invoke(false); }
}
