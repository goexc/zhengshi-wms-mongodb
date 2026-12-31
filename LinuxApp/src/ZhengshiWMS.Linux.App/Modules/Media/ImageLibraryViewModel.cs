using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Linux.App.Modules.Finance;
using ZhengshiWMS.Linux.App.Navigation;
using ZhengshiWMS.Linux.App.Services;

namespace ZhengshiWMS.Linux.App.Modules.Media;

public sealed record ImageLibraryRowVm(string Key, string DisplayName, string FullUrl);

public sealed partial class ImageLibraryViewModel : ObservableObject, INavigationAware, IRefreshablePage, IDisposable
{
    private readonly IWmsApiClient _apiClient;
    private readonly ILinuxDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private readonly Action<string, bool> _onNotify;
    private CancellationTokenSource? _loadCts;

    public ObservableCollection<ImageLibraryRowVm> Images { get; } = [];
    public IReadOnlyList<FilterChoice> ScopeOptions { get; } =
    [
        new("", "全部业务目录"),
        new(ClientConstants.OutboundReceiptImageScope, "出库回单 (outbound_receipt)"),
        new(ClientConstants.InboundReceiptImageScope, "入库回单 (inbound_receipt)"),
        new(ClientConstants.AcceptanceImageScope, "承兑票据 (acceptance)"),
        new(ClientConstants.InvoiceImageScope, "销项发票 (invoice)"),
        new(ClientConstants.SupplierInvoiceImageScope, "进项发票 (supplier_invoice)")
    ];

    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private FilterChoice _selectedScope;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isUploading;

    public int TotalPages => TotalCount <= 0 ? 1 : (int)Math.Ceiling(TotalCount / 30d);
    public string PageSummary => $"共 {TotalCount} 个图片素材 · 第 {CurrentPage} / {TotalPages} 页";
    public bool CanPrevPage => !IsLoading && CurrentPage > 1;
    public bool CanNextPage => !IsLoading && CurrentPage < TotalPages;
    public bool IsEmpty => !IsLoading && Images.Count == 0;

    public ImageLibraryViewModel(IWmsApiClient apiClient, ILinuxDialogService dialogs, IClipboardService clipboard, Action<string, bool> onNotify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _onNotify = onNotify;
        _selectedScope = ScopeOptions[0];
    }

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (Images.Count == 0) await LoadAsync();
    }

    public Task RefreshPageAsync() => LoadAsync();

    [RelayCommand] private async Task QueryAsync() { CurrentPage = 1; await LoadAsync(); }
    [RelayCommand] private Task PrevPageAsync() { if (!CanPrevPage) return Task.CompletedTask; CurrentPage--; return LoadAsync(); }
    [RelayCommand] private Task NextPageAsync() { if (!CanNextPage) return Task.CompletedTask; CurrentPage++; return LoadAsync(); }

    [RelayCommand]
    private async Task UploadImagesAsync()
    {
        if (IsUploading) return;
        var paths = await _dialogs.PickImageFilesAsync("选择要上传至素材库的图片");
        if (paths is null || paths.Count == 0) return;

        var scope = string.IsNullOrWhiteSpace(SelectedScope?.Value) ? ClientConstants.OutboundReceiptImageScope : SelectedScope.Value;
        IsUploading = true;
        try
        {
            foreach (var p in paths)
            {
                await _apiClient.UploadScopedImageAsync(p, scope);
            }
            _onNotify($"已上传 {paths.Count} 张素材图片", false);
            CurrentPage = 1;
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("上传失败", ApiErrorFormatter.Format(ex)); }
        finally { IsUploading = false; }
    }

    [RelayCommand]
    private Task PreviewImageAsync(ImageLibraryRowVm? row)
        => row is null ? Task.CompletedTask : _dialogs.ShowAttachmentsAsync($"素材预览 · {row.DisplayName}", Images.Select(i => i.Key).ToList(), Images.IndexOf(row));

    [RelayCommand]
    private void CopyUrl(ImageLibraryRowVm? row)
    {
        if (row is null) return;
        _clipboard.SetText(row.FullUrl);
        _onNotify($"已复制图片地址：{row.DisplayName}", false);
    }

    [RelayCommand]
    private async Task DeleteImageAsync(ImageLibraryRowVm? row)
    {
        if (row is null) return;
        if (!await _dialogs.ConfirmAsync("删除素材图片", $"确定永久删除图片「{row.DisplayName}」吗？若仍有单据引用此图将导致单据无法显示原图。", warning: true)) return;
        try
        {
            await _apiClient.RemoveImageAsync(row.Key);
            _onNotify($"已删除素材：{row.DisplayName}", false);
            await LoadAsync();
        }
        catch (Exception ex) { await _dialogs.ShowErrorAsync("删除失败", ApiErrorFormatter.Format(ex)); }
    }

    private async Task LoadAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsLoading = true;
        try
        {
            var data = await _apiClient.GetImagesAsync(new ImageLibraryQuery
            {
                Page = CurrentPage, Size = 30,
                Name = string.IsNullOrWhiteSpace(FilterName) ? null : FilterName.Trim(),
                Scope = string.IsNullOrWhiteSpace(SelectedScope?.Value) ? null : SelectedScope.Value
            }, ct);
            if (ct.IsCancellationRequested) return;
            Images.Clear();
            foreach (var img in data.List ?? [])
            {
                var name = !string.IsNullOrWhiteSpace(img.Alt) ? img.Alt : Path.GetFileName(img.Url.Split('?', '#')[0]);
                Images.Add(new ImageLibraryRowVm(img.Url, name, _apiClient.BuildImageUrl(img.Url)));
            }
            TotalCount = data.Total;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _onNotify($"加载素材库失败：{ApiErrorFormatter.Format(ex)}", true); }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
                OnPropertyChanged(nameof(TotalPages));
                OnPropertyChanged(nameof(PageSummary));
                OnPropertyChanged(nameof(CanPrevPage));
                OnPropertyChanged(nameof(CanNextPage));
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    public void Dispose() { _loadCts?.Cancel(); _loadCts?.Dispose(); }
}
