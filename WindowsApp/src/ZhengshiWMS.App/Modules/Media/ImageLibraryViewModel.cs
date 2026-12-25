using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Navigation;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Export;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Media;

public sealed partial class ImageCardVm : ObservableObject
{
    [ObservableProperty] private bool _isSelected;

    public ImageCardVm(ImageLibraryItem item, IWmsApiClient apiClient, string thumbSuffix = "_296x148")
    {
        Item = item;
        Key = item.Url;
        DisplayName = string.IsNullOrWhiteSpace(item.Alt) ? item.Url : item.Alt;
        FullUrl = apiClient.BuildImageUrl(item.Url);
        var ext = System.IO.Path.GetExtension(item.Url).ToLowerInvariant();
        // WPF <Image> 原生仅支持位图格式，排除 .svg 避免加载空白，改为展示 SVG 徽章；非图片返回 null 避免 ImageSourceConverter 空串异常
        IsImageFile = ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".bmp";
        ThumbUrl = IsImageFile ? apiClient.BuildImageUrl(item.Url, thumbSuffix) : null;
        FileBadge = string.IsNullOrEmpty(ext) ? "FILE" : ext.TrimStart('.').ToUpperInvariant();
    }

    public ImageLibraryItem Item { get; }
    public string Key { get; }
    public string DisplayName { get; }
    public string FullUrl { get; }
    public bool IsImageFile { get; }
    public string? ThumbUrl { get; }
    public string FileBadge { get; }
}

public sealed partial class ImageLibraryViewModel : ObservableObject, INavigationAware, IRefreshablePage
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService? _clipboard;
    private readonly Action<string, bool> _notify;
    private bool _initialized;

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 30;
    [ObservableProperty] private long _totalCount;

    public ObservableCollection<ImageCardVm> Items { get; } = [];
    public string SummaryText => $"素材总数 {TotalCount:N0} 项（公共素材库）";

    public ImageLibraryViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        IClipboardService? clipboard,
        Action<string, bool> notify)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _notify = notify;
    }

    partial void OnTotalCountChanged(long value) => OnPropertyChanged(nameof(SummaryText));

    public async Task OnNavigatedToAsync(NavigationRequest request)
    {
        if (!_initialized)
        {
            _initialized = true;
            await LoadPageAsync(1);
        }
    }

    public Task RefreshPageAsync() => LoadPageAsync(CurrentPage);

    [RelayCommand]
    public Task QueryAsync() => LoadPageAsync(1);

    [RelayCommand]
    private async Task ResetAsync()
    {
        FilterName = string.Empty;
        await LoadPageAsync(1);
    }

    public async Task LoadPageAsync(int page)
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var safePage = Math.Max(1, page);
            var safeName = (FilterName ?? string.Empty).Trim();
            if (safeName.Length > 20)
            {
                safeName = safeName[..20];
                FilterName = safeName;
            }

            var data = await _apiClient.GetImagesAsync(new ImageLibraryQuery
            {
                Page = safePage,
                Size = Math.Clamp(PageSize, 5, 100),
                Name = string.IsNullOrWhiteSpace(safeName) ? null : safeName,
                Scope = null // 与 Web /image 一致，默认查询公共图片库
            });

            CurrentPage = safePage;
            TotalCount = data.Total;
            Items.Clear();
            foreach (var item in data.List)
            {
                Items.Add(new ImageCardVm(item, _apiClient, "_296x148"));
            }
            _notify($"素材库已加载：共 {TotalCount} 项", false);
        }
        catch (Exception ex)
        {
            _notify($"加载素材库失败：{ApiErrorFormatter.Format(ex)}", true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task UploadAsync()
    {
        if (IsUploading) return;
        var files = _dialogs.PickImageFiles("上传图片到公共素材库（支持多选，逐张上传）");
        if (files is null || files.Count == 0) return;

        IsUploading = true;
        var uploaded = 0;
        var failures = new List<string>();
        try
        {
            foreach (var file in files)
            {
                try
                {
                    await _apiClient.UploadScopedImageAsync(file, string.Empty);
                    uploaded++;
                }
                catch (Exception ex)
                {
                    failures.Add($"{System.IO.Path.GetFileName(file)}：{ApiErrorFormatter.Format(ex)}");
                }
            }

            if (uploaded > 0)
            {
                _notify($"成功上传 {uploaded} 张图片至素材库", false);
                await LoadPageAsync(1);
            }
            if (failures.Count > 0)
            {
                _dialogs.ShowWarning("部分图片上传失败", string.Join("\r\n", failures));
            }
        }
        finally
        {
            IsUploading = false;
        }
    }

    [RelayCommand]
    private async Task PreviewAsync(ImageCardVm? card)
    {
        if (card is null) return;
        var allKeys = Items.Select(x => x.Key).ToList();
        await _dialogs.OpenAttachmentAsync(card.Key, allKeys);
    }

    [RelayCommand]
    private void CopyUrl(ImageCardVm? card)
    {
        if (card is null) return;
        if (_clipboard is not null)
        {
            _clipboard.SetText(card.FullUrl);
            _notify($"已复制图片链接：{card.FullUrl}", false);
        }
        else
        {
            _dialogs.ShowInfo("图片链接", card.FullUrl);
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(ImageCardVm? card)
    {
        if (card is null) return;
        if (!_dialogs.Confirm(
            "删除素材图片",
            $"确定删除图片「{card.DisplayName}」吗？\r\n若该图片仍被物料、往来档案或业务单据引用，服务端将自动拦截保护。",
            warning: true))
        {
            return;
        }
        try
        {
            await _apiClient.RemoveImageAsync(card.Key);
            _notify($"已删除图片「{card.DisplayName}」", false);
            await LoadPageAsync(CurrentPage);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("删除失败", ApiErrorFormatter.Format(ex));
        }
    }
}
