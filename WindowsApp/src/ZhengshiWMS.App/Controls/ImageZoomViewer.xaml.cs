using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.App.Controls;

public partial class ImageZoomViewer : UserControl
{
    private const double MinZoom = 0.5;
    private const double MaxZoom = 3.0;
    private const int MaxCacheEntries = 24;

    private readonly Dictionary<string, BitmapSource> _bitmapCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _cacheOrder = new();
    private Func<string, CancellationToken, Task<byte[]>>? _loader;
    private IReadOnlyList<string> _references = [];
    private int _index;
    private double _zoom = 1.0;
    private double _angle;
    private bool _isDragging;
    private Point _dragStart;
    private double _originX;
    private double _originY;
    private CancellationTokenSource? _loadCts;

    public static readonly DependencyProperty AllowUploadProperty =
        DependencyProperty.Register(nameof(AllowUpload), typeof(bool), typeof(ImageZoomViewer),
            new PropertyMetadata(false, OnAllowUploadChanged));

    public event Action? UploadRequested;

    public bool AllowUpload
    {
        get => (bool)GetValue(AllowUploadProperty);
        set => SetValue(AllowUploadProperty, value);
    }

    public double CurrentZoom => _zoom;
    public double CurrentRotationAngle => _angle;
    public int CurrentIndex => _index;

    public ImageZoomViewer()
    {
        InitializeComponent();
        Unloaded += (_, _) =>
        {
            CancelLoad();
            _isDragging = false;
            PreviewImage.Source = null;
            _bitmapCache.Clear();
            _cacheOrder.Clear();
        };
        ViewportBorder.LostMouseCapture += (_, _) => _isDragging = false;
        UpdateControlsState();
    }

    private static void OnAllowUploadChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ImageZoomViewer viewer)
        {
            viewer.UploadBtn.Visibility = viewer.AllowUpload ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public Task LoadReferencesAsync(
        IReadOnlyList<string> references,
        Func<string, CancellationToken, Task<byte[]>> loader,
        int startIndex = 0)
    {
        _loader = loader;
        _references = references ?? [];
        _index = _references.Count == 0 ? 0 : Math.Clamp(startIndex, 0, _references.Count - 1);
        ResetTransform();
        return LoadCurrentAsync();
    }

    public Task LoadReferencesAsync(IWmsApiClient apiClient, IReadOnlyList<string> references, int startIndex = 0)
        => LoadReferencesAsync(references, (reference, ct) => apiClient.DownloadImageAsync(reference, ct), startIndex);

    public void SetZoom(double factor)
    {
        _zoom = Math.Clamp(Math.Round(factor, 2), MinZoom, MaxZoom);
        ImgScale.ScaleX = _zoom;
        ImgScale.ScaleY = _zoom;
        ZoomLabel.Text = $"{Math.Round(_zoom * 100)}%";
    }

    public void RotateBy(double deltaDegrees)
    {
        _angle = (_angle + deltaDegrees) % 360;
        if (_angle < 0) _angle += 360;
        ImgRotate.Angle = _angle;
    }

    public void ResetTransform()
    {
        SetZoom(1.0);
        _angle = 0;
        ImgRotate.Angle = 0;
        ImgTranslate.X = 0;
        ImgTranslate.Y = 0;
    }

    private async Task LoadCurrentAsync()
    {
        CancelLoad();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        UpdateControlsState();
        if (_references.Count == 0)
        {
            PreviewImage.Source = null;
            EmptyOverlay.Visibility = Visibility.Visible;
            EmptyOverlayText.Text = "暂无附件图片可预览";
            StatusText.Text = "暂无图片";
            return;
        }

        var reference = _references[_index];
        ResetTransform();

        if (_bitmapCache.TryGetValue(reference, out var cached))
        {
            PreviewImage.Source = cached;
            EmptyOverlay.Visibility = Visibility.Collapsed;
            StatusText.Text = reference;
            return;
        }

        PreviewImage.Source = null;
        EmptyOverlay.Visibility = Visibility.Visible;
        EmptyOverlayText.Text = "正在加载线上图片……";
        StatusText.Text = "正在加载……";

        if (_loader is null)
        {
            EmptyOverlayText.Text = "未配置图片加载器";
            return;
        }

        try
        {
            var bytes = await _loader(reference, ct);
            if (ct.IsCancellationRequested) return;

            var bmp = DecodeBitmap(bytes, decodePixelWidth: 1600);
            CacheBitmap(reference, bmp);
            PreviewImage.Source = bmp;
            EmptyOverlay.Visibility = Visibility.Collapsed;
            StatusText.Text = reference;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            var msg = ApiErrorFormatter.Format(ex);
            EmptyOverlay.Visibility = Visibility.Visible;
            EmptyOverlayText.Text = $"加载图片失败：{msg}";
            StatusText.Text = $"加载失败：{msg}";
        }
    }

    private void CacheBitmap(string key, BitmapSource bmp)
    {
        if (_bitmapCache.ContainsKey(key)) return;
        while (_cacheOrder.Count >= MaxCacheEntries)
        {
            var oldest = _cacheOrder.Dequeue();
            _bitmapCache.Remove(oldest);
        }
        _bitmapCache[key] = bmp;
        _cacheOrder.Enqueue(key);
    }

    private static BitmapSource DecodeBitmap(byte[] bytes, int decodePixelWidth)
    {
        using var ms = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        if (decodePixelWidth > 0)
        {
            bmp.DecodePixelWidth = decodePixelWidth;
        }
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private void UpdateControlsState()
    {
        if (_references.Count == 0)
        {
            IndexText.Text = "0 / 0";
            PrevBtn.IsEnabled = false;
            NextBtn.IsEnabled = false;
            return;
        }
        IndexText.Text = $"{_index + 1} / {_references.Count}";
        PrevBtn.IsEnabled = _index > 0;
        NextBtn.IsEnabled = _index < _references.Count - 1;
    }

    private void CancelLoad()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
    }

    private void OnZoomOutClick(object sender, RoutedEventArgs e) => SetZoom(_zoom - 0.25);
    private void OnZoomInClick(object sender, RoutedEventArgs e) => SetZoom(_zoom + 0.25);
    private void OnRotateLeftClick(object sender, RoutedEventArgs e) => RotateBy(-90);
    private void OnRotateRightClick(object sender, RoutedEventArgs e) => RotateBy(90);
    private void OnResetClick(object sender, RoutedEventArgs e) => ResetTransform();
    private void OnUploadClick(object sender, RoutedEventArgs e) => UploadRequested?.Invoke();

    private async void OnPrevClick(object sender, RoutedEventArgs e)
    {
        if (_index <= 0) return;
        _index--;
        try
        {
            await LoadCurrentAsync();
        }
        catch
        {
            // LoadCurrentAsync 内部已处理错误展示
        }
    }

    private async void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (_index >= _references.Count - 1) return;
        _index++;
        try
        {
            await LoadCurrentAsync();
        }
        catch
        {
            // LoadCurrentAsync 内部已处理错误展示
        }
    }

    private void OnViewportMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var delta = e.Delta > 0 ? 0.15 : -0.15;
        SetZoom(_zoom + delta);
        e.Handled = true;
    }

    private void OnViewportMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ResetTransform();
            e.Handled = true;
            return;
        }
        _isDragging = true;
        _dragStart = e.GetPosition(ViewportBorder);
        _originX = ImgTranslate.X;
        _originY = ImgTranslate.Y;
        ViewportBorder.CaptureMouse();
    }

    private void OnViewportMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        ViewportBorder.ReleaseMouseCapture();
    }

    private void OnViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging) return;
        var current = e.GetPosition(ViewportBorder);
        ImgTranslate.X = _originX + (current.X - _dragStart.X);
        ImgTranslate.Y = _originY + (current.Y - _dragStart.Y);
    }
}
