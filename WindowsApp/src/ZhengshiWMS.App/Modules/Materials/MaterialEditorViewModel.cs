using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Materials;

public sealed partial class MaterialEditorViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly MaterialItem? _editing;

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _model = string.Empty;
    [ObservableProperty] private string _specification = string.Empty;
    [ObservableProperty] private string _material = string.Empty;
    [ObservableProperty] private string _surfaceTreatment = string.Empty;
    [ObservableProperty] private string _strengthGrade = string.Empty;
    [ObservableProperty] private string _quantityText = "0";
    [ObservableProperty] private string _unit = string.Empty;
    [ObservableProperty] private string _initialPriceText = string.Empty;
    [ObservableProperty] private string _remark = string.Empty;
    [ObservableProperty] private string _imageKey = string.Empty;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private bool _isBusy;

    public bool IsCreate => _editing is null;
    public string WindowTitle => IsCreate ? "新增物料" : $"编辑物料 · {_editing!.Model}";
    public bool HasImage => !string.IsNullOrWhiteSpace(ImageKey);
    public string? ImagePreviewUrl =>
        HasImage && !ImageKey.Trim().EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            ? _apiClient.BuildImageUrl(ImageKey, "_148x148")
            : null;

    public event Action<bool>? CloseRequested;

    public MaterialEditorViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        MaterialItem? editingMaterial)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _editing = editingMaterial;

        if (_editing is not null)
        {
            Name = _editing.Name;
            Model = _editing.Model;
            Specification = _editing.Specification;
            Material = _editing.Material;
            SurfaceTreatment = _editing.SurfaceTreatment;
            StrengthGrade = _editing.StrengthGrade;
            QuantityText = _editing.Quantity.ToString("0.###", CultureInfo.InvariantCulture);
            Unit = _editing.Unit;
            Remark = _editing.Remark;
            ImageKey = _editing.Image;
        }
    }

    partial void OnImageKeyChanged(string value)
    {
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(ImagePreviewUrl));
    }

    [RelayCommand]
    private void PickFromLibrary()
    {
        var picked = _dialogs.ShowImageLibraryPickerDialog(scope: string.Empty, multiSelect: false, maxCount: 1);
        if (picked is { Count: > 0 })
        {
            ImageKey = picked[0];
        }
    }

    [RelayCommand]
    private async Task UploadLocalImageAsync()
    {
        if (IsBusy) return;
        var files = _dialogs.PickImageFiles("选择物料图片");
        if (files is null || files.Count == 0) return;
        ErrorMessage = string.Empty;
        IsBusy = true;
        try
        {
            var url = await _apiClient.UploadScopedImageAsync(files[0], string.Empty);
            ImageKey = url;
        }
        catch (Exception ex)
        {
            ErrorMessage = $"上传图片失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task PreviewImageAsync()
    {
        if (!HasImage) return;
        await _dialogs.OpenAttachmentAsync(ImageKey, [ImageKey]);
    }

    [RelayCommand]
    private void ClearImage() => ImageKey = string.Empty;

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        ErrorMessage = string.Empty;

        decimal quantity = 0m;
        var qtyRaw = QuantityText.Trim();
        if (!string.IsNullOrEmpty(qtyRaw)
            && !MoneyPrecision.TryParseStrictDecimal(qtyRaw, out quantity))
        {
            ErrorMessage = "安全库存必须为大于等于 0 的有效数字（禁止逗号等非法字符）";
            return;
        }

        decimal? initialPrice = null;
        if (IsCreate && !string.IsNullOrWhiteSpace(InitialPriceText))
        {
            if (!MoneyPrecision.TryParseStrictDecimal(InitialPriceText, out var parsedPrice))
            {
                ErrorMessage = "初始单价必须为大于等于 0 的有效数字（禁止逗号等非法字符）";
                return;
            }
            if (parsedPrice > 0m)
            {
                initialPrice = Math.Round(parsedPrice, 3, MidpointRounding.AwayFromZero);
            }
        }

        var req = new MaterialSaveRequest
        {
            Id = _editing?.Id,
            Name = Name.Trim(),
            Model = Model.Trim(),
            Image = string.IsNullOrWhiteSpace(ImageKey) ? null : ImageKey.Trim(),
            Specification = Specification.Trim(),
            Material = string.IsNullOrWhiteSpace(Material) ? null : Material.Trim(),
            SurfaceTreatment = string.IsNullOrWhiteSpace(SurfaceTreatment) ? null : SurfaceTreatment.Trim(),
            StrengthGrade = string.IsNullOrWhiteSpace(StrengthGrade) ? null : StrengthGrade.Trim(),
            Quantity = Math.Round(quantity, 3, MidpointRounding.AwayFromZero),
            Unit = string.IsNullOrWhiteSpace(Unit) ? null : Unit.Trim(),
            Remark = string.IsNullOrWhiteSpace(Remark) ? null : Remark.Trim(),
            Price = initialPrice
        };

        var err = MaterialQuoteCalculator.ValidateMaterialSave(req, IsCreate);
        if (err is not null)
        {
            ErrorMessage = err;
            return;
        }

        IsBusy = true;
        try
        {
            if (IsCreate)
            {
                await _apiClient.AddMaterialAsync(req);
            }
            else
            {
                await _apiClient.UpdateMaterialAsync(req);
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
    private void Cancel() => CloseRequested?.Invoke(false);
}
