using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Export;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class AttachmentViewerWindow : Window
{
    private readonly IAttachmentFileService? _fileService;
    private readonly IReadOnlyList<string> _references = [];
    private int _index;
    private double _zoom = 1.0;
    private double _rotation;
    private string? _currentLocalPath;
    private Bitmap? _bitmap;

    public AttachmentViewerWindow()
    {
        InitializeComponent();
    }

    public AttachmentViewerWindow(string title, IReadOnlyList<string> references, int startIndex, IAttachmentFileService fileService) : this()
    {
        Title = title;
        _fileService = fileService;
        _references = references;
        _index = references.Count > 0 ? Math.Clamp(startIndex, 0, references.Count - 1) : 0;

        Opened += async (_, _) => await LoadCurrentAsync();
        Closed += (_, _) => _bitmap?.Dispose();
    }

    private async Task LoadCurrentAsync()
    {
        if (_fileService is null || _references.Count == 0)
        {
            ShowStatus("没有可预览的附件。");
            return;
        }

        _zoom = 1.0;
        _rotation = 0;
        ApplyTransform();
        _currentLocalPath = null;

        var reference = _references[_index];
        var name = _fileService.ResolveFileName(reference);
        CaptionText.Text = $"第 {_index + 1} / {_references.Count} 项 · {name}";
        ShowStatus("正在下载附件预览……");

        try
        {
            var localPath = await _fileService.DownloadToPreviewCacheAsync(reference);
            _currentLocalPath = localPath;

            if (_fileService.IsImageReference(reference))
            {
                var old = _bitmap;
                await using var fs = File.OpenRead(localPath);
                _bitmap = new Bitmap(fs);
                PreviewImg.Source = _bitmap;
                PreviewImg.IsVisible = true;
                StatusText.IsVisible = false;
                old?.Dispose();
            }
            else
            {
                PreviewImg.IsVisible = false;
                ShowStatus($"非图片格式附件（{name}）已缓存至本地，点击右上角「系统程序打开」即可使用系统默认程序查阅。");
            }
        }
        catch (Exception ex)
        {
            ShowStatus($"加载附件失败：{ApiErrorFormatter.Format(ex)}");
        }
    }

    private void ShowStatus(string text)
    {
        StatusText.Text = text;
        StatusText.IsVisible = true;
    }

    private void ApplyTransform()
    {
        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(_zoom, _zoom));
        group.Children.Add(new RotateTransform(_rotation));
        PreviewImg.RenderTransform = group;
    }

    private async void Prev_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_references.Count <= 1) return;
        _index = (_index - 1 + _references.Count) % _references.Count;
        await LoadCurrentAsync();
    }

    private async void Next_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_references.Count <= 1) return;
        _index = (_index + 1) % _references.Count;
        await LoadCurrentAsync();
    }

    private void ZoomIn_OnClick(object? sender, RoutedEventArgs e)
    {
        _zoom = Math.Min(3.0, _zoom + 0.25);
        ApplyTransform();
    }

    private void ZoomOut_OnClick(object? sender, RoutedEventArgs e)
    {
        _zoom = Math.Max(0.5, _zoom - 0.25);
        ApplyTransform();
    }

    private void Rotate_OnClick(object? sender, RoutedEventArgs e)
    {
        _rotation = (_rotation + 90) % 360;
        ApplyTransform();
    }

    private void Reset_OnClick(object? sender, RoutedEventArgs e)
    {
        _zoom = 1.0;
        _rotation = 0;
        ApplyTransform();
    }

    private void OpenExternal_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_fileService is null || string.IsNullOrWhiteSpace(_currentLocalPath)) return;
        try
        {
            _fileService.OpenWithDefaultApp(_currentLocalPath);
        }
        catch (Exception ex)
        {
            ShowStatus($"无法打开：{ex.Message}");
        }
    }

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();
}
