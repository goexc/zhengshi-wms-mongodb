using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Materials;

public sealed record MaterialPriceRowVm(
    MaterialPriceItem Raw,
    string CustomerName,
    string PriceText,
    string SinceText,
    string SourceLabel,
    bool CanDelete);

public sealed partial class MaterialPricesViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly bool _canEdit;

    public MaterialItem Material { get; }
    public ObservableCollection<MaterialPriceRowVm> Prices { get; } = [];
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public string WindowTitle => $"历史参考价管理 · {Material.Model} ({Material.Name})";
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public bool IsEmpty => !IsLoading && Prices.Count == 0 && !HasError;

    public MaterialPricesViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, MaterialItem material, bool canEdit)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        Material = material;
        _canEdit = canEdit;
    }

    partial void OnErrorMessageChanged(string value) { OnPropertyChanged(nameof(HasError)); OnPropertyChanged(nameof(IsEmpty)); }

    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = string.Empty;
        try
        {
            var list = await _apiClient.GetMaterialPricesAsync(Material.Id, null);
            Prices.Clear();
            foreach (var p in list)
            {
                Prices.Add(new MaterialPriceRowVm(
                    p,
                    string.IsNullOrWhiteSpace(p.CustomerName) ? "通用参考价" : p.CustomerName,
                    $"¥{OutboundDomainHelper.FormatUnitPrice(p.Price)}",
                    p.Since > 0 ? BeijingTime.FormatDate(p.Since) : "—",
                    OutboundDomainHelper.PriceSourceLabel(p.SourceType),
                    _canEdit));
            }
        }
        catch (Exception ex) { ErrorMessage = $"加载参考价失败：{ApiErrorFormatter.Format(ex)}"; }
        finally { IsLoading = false; OnPropertyChanged(nameof(IsEmpty)); }
    }

    [RelayCommand]
    private async Task DeletePriceAsync(MaterialPriceRowVm? row)
    {
        if (row is null || !row.CanDelete) return;
        if (!await _dialogs.ConfirmAsync("删除历史参考价", $"确定删除「{row.CustomerName}」的参考价 {row.PriceText} 吗？", warning: true)) return;
        try
        {
            await _apiClient.DeleteMaterialPriceAsync(Material.Id, row.Raw.CustomerId ?? string.Empty, row.Raw.Price);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("删除失败", ApiErrorFormatter.Format(ex)); }
    }
}
