using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Media;

public sealed partial class ImageLibraryPickerViewModel : ObservableObject
{
    private readonly IWmsApiClient _apiClient;
    private readonly IDialogService _dialogs;
    private readonly string _scope;
    private readonly bool _multiSelect;
    private readonly int _maxCount;
    private readonly List<string> _selectedKeys = [];

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isUploading;
    [ObservableProperty] private string _filterName = string.Empty;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _pageSize = 12;
    [ObservableProperty] private long _totalCount;
    [ObservableProperty] private string _statusMessage = string.Empty;

    public ObservableCollection<ImageCardVm> Items { get; } = [];
    public string WindowTitle => _multiSelect ? $"从素材库选择（最多 {_maxCount} 项）" : "从素材库选择图片";
    public string ConfirmButtonText => _selectedKeys.Count > 0 ? $"确认选择 ({_selectedKeys.Count})" : "确认选择";
    public bool CanConfirm => !IsUploading && _selectedKeys.Count > 0;

    public event Action<bool>? CloseRequested;

    public ImageLibraryPickerViewModel(
        IWmsApiClient apiClient,
        IDialogService dialogs,
        string scope = "",
        bool multiSelect = false,
        int maxCount = 1)
    {
        _apiClient = apiClient;
        _dialogs = dialogs;
        _scope = scope?.Trim() ?? string.Empty;
        _multiSelect = multiSelect;
        _maxCount = Math.Max(1, maxCount);
    }

    public IReadOnlyList<string> GetSelectedKeys() => _selectedKeys.ToList();

    public Task InitializeAsync() => LoadPageAsync(1);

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
        StatusMessage = string.Empty;
        try
        {
            var safePage = Math.Max(1, page);
            var safeName = (FilterName ?? string.Empty).Trim();
            if (safeName.Length > 20) safeName = safeName[..20];

            var data = await _apiClient.GetImagesAsync(new ImageLibraryQuery
            {
                Page = safePage,
                Size = Math.Clamp(PageSize, 5, 100),
                Name = string.IsNullOrWhiteSpace(safeName) ? null : safeName,
                Scope = string.IsNullOrWhiteSpace(_scope) ? null : _scope
            });

            CurrentPage = safePage;
            TotalCount = data.Total;
            Items.Clear();
            foreach (var item in data.List)
            {
                var card = new ImageCardVm(item, _apiClient, "_148x148")
                {
                    IsSelected = _selectedKeys.Contains(item.Url, StringComparer.Ordinal)
                };
                Items.Add(card);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"加载素材库失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void ToggleSelect(ImageCardVm? card)
    {
        if (card is null) return;
        if (_selectedKeys.Contains(card.Key, StringComparer.Ordinal))
        {
            _selectedKeys.Remove(card.Key);
            card.IsSelected = false;
        }
        else
        {
            if (!_multiSelect)
            {
                _selectedKeys.Clear();
                foreach (var item in Items) item.IsSelected = false;
                _selectedKeys.Add(card.Key);
                card.IsSelected = true;
            }
            else
            {
                if (_selectedKeys.Count >= _maxCount)
                {
                    StatusMessage = $"最多可选择 {_maxCount} 项素材";
                    return;
                }
                _selectedKeys.Add(card.Key);
                card.IsSelected = true;
            }
        }

        OnPropertyChanged(nameof(ConfirmButtonText));
        OnPropertyChanged(nameof(CanConfirm));
    }

    [RelayCommand]
    private async Task UploadAndSelectAsync()
    {
        if (IsUploading) return;
        var allowedSlots = _multiSelect ? Math.Max(0, _maxCount - _selectedKeys.Count) : 1;
        if (allowedSlots <= 0)
        {
            StatusMessage = $"已达到最多 {_maxCount} 项选择上限，请先取消部分已选项后再上传";
            return;
        }

        var files = string.IsNullOrWhiteSpace(_scope)
            ? _dialogs.PickImageFiles("选择要上传的图片")
            : _dialogs.PickAttachmentFiles("选择要上传的凭证附件");
        if (files is null || files.Count == 0) return;

        IsUploading = true;
        OnPropertyChanged(nameof(CanConfirm));
        StatusMessage = "正在上传文件，请稍候...";
        try
        {
            var uploadedKeys = new List<string>();
            foreach (var file in files.Take(allowedSlots))
            {
                var key = await _apiClient.UploadScopedImageAsync(file, _scope);
                uploadedKeys.Add(key);
            }

            if (uploadedKeys.Count > 0)
            {
                if (!_multiSelect) _selectedKeys.Clear();
                foreach (var k in uploadedKeys)
                {
                    if (!_selectedKeys.Contains(k, StringComparer.Ordinal) && _selectedKeys.Count < _maxCount)
                    {
                        _selectedKeys.Add(k);
                    }
                }
                StatusMessage = $"已上传并选中 {uploadedKeys.Count} 项素材";
                await LoadPageAsync(1);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"上传失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            IsUploading = false;
            OnPropertyChanged(nameof(ConfirmButtonText));
            OnPropertyChanged(nameof(CanConfirm));
        }
    }

    [RelayCommand]
    private void Confirm()
    {
        if (!CanConfirm) return;
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        if (IsUploading) return;
        CloseRequested?.Invoke(false);
    }
}
