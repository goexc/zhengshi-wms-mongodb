using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhengshiWMS.App.Controls;

/// <summary>
/// 可复用的单价输入框悬停历史单价浮层（对齐 Web 端 el-popover trigger="hover" 体验）：
/// - 页面内共享单一 Popup 实例，适配虚拟化 DataGrid 行复用且杜绝多浮层重叠；
/// - 鼠标从输入框移入浮层无闪烁，移出两者后延迟关闭；
/// - 点击标签直接回填单价；点击非报价单标签「×」先关闭浮层再走二次确认删除，避免 Topmost 浮层遮挡确认框。
/// </summary>
public partial class PriceHistoryHoverPopover : UserControl
{
    private sealed record CacheEntry(DateTimeOffset CachedAt, IReadOnlyList<PriceHistoryTagItem> Items);

    private readonly DispatcherTimer _openTimer;
    private readonly DispatcherTimer _closeTimer;
    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);

    private FrameworkElement? _pendingTarget;
    private PriceHistoryHoverRequest? _pendingRequest;
    private FrameworkElement? _activeTarget;
    private PriceHistoryHoverRequest? _activeRequest;
    private CancellationTokenSource? _loadCts;
    private int _requestSeq;

    private Window? _hostWindow;
    private ScrollViewer? _activeScrollViewer;
    private IReadOnlyList<PriceHistoryTagItem> _currentItems = [];

    public TimeSpan HoverOpenDelay { get; set; } = TimeSpan.FromMilliseconds(120);
    public TimeSpan HoverCloseDelay { get; set; } = TimeSpan.FromMilliseconds(240);
    public TimeSpan CacheTtl { get; set; } = TimeSpan.FromSeconds(15);

    public PlacementMode Placement
    {
        get => HostPopup.Placement;
        set => HostPopup.Placement = value;
    }

    public bool IsOpen => HostPopup.IsOpen;
    public string CurrentTitle => TitleText.Text;
    public string CurrentState { get; private set; } = "closed";
    public IReadOnlyList<PriceHistoryTagItem> CurrentItems => _currentItems;

    public PriceHistoryHoverPopover()
    {
        InitializeComponent();

        _openTimer = new DispatcherTimer { Interval = HoverOpenDelay };
        _openTimer.Tick += OnOpenTimerTick;

        _closeTimer = new DispatcherTimer { Interval = HoverCloseDelay };
        _closeTimer.Tick += OnCloseTimerTick;

        IsVisibleChanged += OnSelfIsVisibleChanged;
        Unloaded += OnSelfUnloaded;
    }

    public void BeginHover(FrameworkElement target, PriceHistoryHoverRequest request)
    {
        if (target is null || request is null || !target.IsEnabled || !target.IsVisible)
        {
            return;
        }

        _closeTimer.Stop();

        if (HostPopup.IsOpen
            && ReferenceEquals(_activeTarget, target)
            && string.Equals(_activeRequest?.CacheKey, request.CacheKey, StringComparison.Ordinal))
        {
            return;
        }

        _pendingTarget = target;
        _pendingRequest = request;

        if (HoverOpenDelay <= TimeSpan.Zero)
        {
            _openTimer.Stop();
            _ = OpenForInternalAsync(target, request, requireMouseOver: false);
            return;
        }

        _openTimer.Stop();
        _openTimer.Interval = HoverOpenDelay;
        _openTimer.Start();
    }

    public void EndHover(FrameworkElement target)
    {
        if (ReferenceEquals(_pendingTarget, target))
        {
            _openTimer.Stop();
            _pendingTarget = null;
            _pendingRequest = null;
        }

        if (HostPopup.IsOpen && ReferenceEquals(_activeTarget, target))
        {
            ScheduleClose();
        }
    }

    /// <summary>
    /// 立即为指定目标打开并完成一次加载（用于测试或键盘主动触发展示）。
    /// </summary>
    public Task OpenAsync(FrameworkElement target, PriceHistoryHoverRequest request)
    {
        _openTimer.Stop();
        _closeTimer.Stop();
        _pendingTarget = target;
        _pendingRequest = request;
        return OpenForInternalAsync(target, request, requireMouseOver: false);
    }

    public void Close()
    {
        _openTimer.Stop();
        _closeTimer.Stop();
        _pendingTarget = null;
        _pendingRequest = null;

        CancelInFlightLoad();
        DetachActiveTargetHooks();

        HostPopup.IsOpen = false;
        HostPopup.PlacementTarget = null;
        _activeTarget = null;
        _activeRequest = null;
        _currentItems = [];
        TagsItemsControl.ItemsSource = null;
        CurrentState = "closed";
    }

    public void InvalidateCache(string? cacheKey = null)
    {
        if (string.IsNullOrWhiteSpace(cacheKey))
        {
            _cache.Clear();
        }
        else
        {
            _cache.Remove(cacheKey);
        }
    }

    public void SelectTag(PriceHistoryTagItem tag)
    {
        if (tag is null || _activeRequest is null)
        {
            return;
        }

        var req = _activeRequest;
        var target = _activeTarget;
        req.OnSelect(req.LineContext, tag);
        Close();

        if (target is TextBox tb && tb.IsLoaded && tb.IsEnabled && tb.IsVisible)
        {
            tb.Focus();
            tb.CaretIndex = tb.Text?.Length ?? 0;
        }
    }

    public async Task<bool> DeleteTagAsync(PriceHistoryTagItem tag)
    {
        if (tag is null || !tag.CanDelete || _activeRequest?.OnDeleteAsync is null)
        {
            return false;
        }

        var req = _activeRequest;
        // 先关闭 Topmost 浮层，避免弹出二次确认框时被 Popup 遮挡
        Close();

        var deleted = await req.OnDeleteAsync(req.LineContext, tag);
        if (deleted)
        {
            InvalidateCache(req.CacheKey);
        }
        return deleted;
    }

    private void OnOpenTimerTick(object? sender, EventArgs e)
    {
        _openTimer.Stop();
        var target = _pendingTarget;
        var request = _pendingRequest;
        _pendingTarget = null;
        _pendingRequest = null;

        if (target is null || request is null)
        {
            return;
        }

        _ = OpenForInternalAsync(target, request, requireMouseOver: true);
    }

    private void OnCloseTimerTick(object? sender, EventArgs e)
    {
        _closeTimer.Stop();
        if (_activeTarget?.IsMouseOver == true || PopupBridge.IsMouseOver)
        {
            return;
        }
        Close();
    }

    private void ScheduleClose()
    {
        if (HoverCloseDelay <= TimeSpan.Zero)
        {
            Close();
            return;
        }
        _closeTimer.Stop();
        _closeTimer.Interval = HoverCloseDelay;
        _closeTimer.Start();
    }

    private async Task OpenForInternalAsync(FrameworkElement target, PriceHistoryHoverRequest request, bool requireMouseOver)
    {
        if (!target.IsEnabled)
        {
            return;
        }
        if (requireMouseOver && (!target.IsLoaded || !target.IsVisible || (!target.IsMouseOver && !PopupBridge.IsMouseOver)))
        {
            return;
        }

        EnsureWindowHooks();
        DetachActiveTargetHooks();
        CancelInFlightLoad();

        _activeTarget = target;
        _activeRequest = request;
        AttachActiveTargetHooks(target);

        TitleText.Text = request.Title;
        HostPopup.PlacementTarget = target;

        if (TryGetCached(request.CacheKey, out var cached))
        {
            ApplyLoadedItems(cached);
            HostPopup.IsOpen = true;
            return;
        }

        ShowLoadingState();
        HostPopup.IsOpen = true;

        var seq = ++_requestSeq;
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        try
        {
            var loaded = await request.LoadAsync(ct);
            if (seq != _requestSeq || ct.IsCancellationRequested || !ReferenceEquals(_activeTarget, target))
            {
                return;
            }

            var list = loaded?.ToList() ?? [];
            if (!string.IsNullOrWhiteSpace(request.CacheKey) && CacheTtl > TimeSpan.Zero)
            {
                _cache[request.CacheKey] = new CacheEntry(DateTimeOffset.UtcNow, list);
            }
            ApplyLoadedItems(list);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (seq != _requestSeq || !ReferenceEquals(_activeTarget, target))
            {
                return;
            }
            ShowErrorState();
        }
    }

    private bool TryGetCached(string cacheKey, out IReadOnlyList<PriceHistoryTagItem> items)
    {
        items = [];
        if (string.IsNullOrWhiteSpace(cacheKey) || CacheTtl <= TimeSpan.Zero)
        {
            return false;
        }
        if (_cache.TryGetValue(cacheKey, out var entry) && DateTimeOffset.UtcNow - entry.CachedAt <= CacheTtl)
        {
            items = entry.Items;
            return true;
        }
        _cache.Remove(cacheKey);
        return false;
    }

    private void ShowLoadingState()
    {
        _currentItems = [];
        TagsItemsControl.ItemsSource = null;
        LoadingText.Visibility = Visibility.Visible;
        ErrorText.Visibility = Visibility.Collapsed;
        EmptyText.Visibility = Visibility.Collapsed;
        TagsScrollViewer.Visibility = Visibility.Collapsed;
        CurrentState = "loading";
    }

    private void ShowErrorState()
    {
        _currentItems = [];
        TagsItemsControl.ItemsSource = null;
        LoadingText.Visibility = Visibility.Collapsed;
        ErrorText.Visibility = Visibility.Visible;
        EmptyText.Visibility = Visibility.Collapsed;
        TagsScrollViewer.Visibility = Visibility.Collapsed;
        CurrentState = "error";
    }

    private void ApplyLoadedItems(IReadOnlyList<PriceHistoryTagItem> items)
    {
        _currentItems = items;
        LoadingText.Visibility = Visibility.Collapsed;
        ErrorText.Visibility = Visibility.Collapsed;

        if (items.Count == 0)
        {
            TagsItemsControl.ItemsSource = null;
            TagsScrollViewer.Visibility = Visibility.Collapsed;
            EmptyText.Visibility = Visibility.Visible;
            CurrentState = "empty";
        }
        else
        {
            EmptyText.Visibility = Visibility.Collapsed;
            TagsItemsControl.ItemsSource = items;
            TagsScrollViewer.Visibility = Visibility.Visible;
            CurrentState = "loaded";
        }
    }

    private void CancelInFlightLoad()
    {
        _requestSeq++;
        if (_loadCts is not null)
        {
            try { _loadCts.Cancel(); } catch { }
            _loadCts.Dispose();
            _loadCts = null;
        }
    }

    private void EnsureWindowHooks()
    {
        var win = Window.GetWindow(this);
        if (ReferenceEquals(win, _hostWindow))
        {
            return;
        }
        DetachWindowHooks();
        _hostWindow = win;
        if (_hostWindow is not null)
        {
            _hostWindow.LocationChanged += OnHostWindowDismissTrigger;
            _hostWindow.SizeChanged += OnHostWindowDismissTrigger;
            _hostWindow.Deactivated += OnHostWindowDismissTrigger;
            _hostWindow.Closed += OnHostWindowClosed;
        }
    }

    private void DetachWindowHooks()
    {
        if (_hostWindow is null)
        {
            return;
        }
        _hostWindow.LocationChanged -= OnHostWindowDismissTrigger;
        _hostWindow.SizeChanged -= OnHostWindowDismissTrigger;
        _hostWindow.Deactivated -= OnHostWindowDismissTrigger;
        _hostWindow.Closed -= OnHostWindowClosed;
        _hostWindow = null;
    }

    private void AttachActiveTargetHooks(FrameworkElement target)
    {
        target.Unloaded += OnActiveTargetDismissTrigger;
        target.IsVisibleChanged += OnActiveTargetVisibleChanged;
        _activeScrollViewer = FindAncestorScrollViewer(target);
        if (_activeScrollViewer is not null)
        {
            _activeScrollViewer.ScrollChanged += OnActiveScrollChanged;
        }
    }

    private void DetachActiveTargetHooks()
    {
        if (_activeTarget is not null)
        {
            _activeTarget.Unloaded -= OnActiveTargetDismissTrigger;
            _activeTarget.IsVisibleChanged -= OnActiveTargetVisibleChanged;
        }
        if (_activeScrollViewer is not null)
        {
            _activeScrollViewer.ScrollChanged -= OnActiveScrollChanged;
            _activeScrollViewer = null;
        }
    }

    private static ScrollViewer? FindAncestorScrollViewer(DependencyObject start)
    {
        var current = start;
        while (current is not null)
        {
            current = VisualTreeHelper.GetParent(current);
            if (current is ScrollViewer sv)
            {
                return sv;
            }
        }
        return null;
    }

    private void OnPopupMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _closeTimer.Stop();
    }

    private void OnPopupMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (HostPopup.IsOpen)
        {
            ScheduleClose();
        }
    }

    private void OnTagSelectClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: PriceHistoryTagItem tag })
        {
            SelectTag(tag);
        }
    }

    private async void OnTagDeleteClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: PriceHistoryTagItem tag })
        {
            await DeleteTagAsync(tag);
        }
    }

    private void OnHostWindowDismissTrigger(object? sender, EventArgs e)
    {
        if (HostPopup.IsOpen || _pendingTarget is not null)
        {
            Close();
        }
    }

    private void OnHostWindowClosed(object? sender, EventArgs e)
    {
        Close();
        DetachWindowHooks();
    }

    private void OnActiveTargetDismissTrigger(object sender, RoutedEventArgs e) => Close();

    private void OnActiveTargetVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
        {
            Close();
        }
    }

    private void OnActiveScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Math.Abs(e.VerticalChange) > 0.1 || Math.Abs(e.HorizontalChange) > 0.1)
        {
            Close();
        }
    }

    private void OnSelfIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
        {
            Close();
        }
    }

    private void OnSelfUnloaded(object sender, RoutedEventArgs e)
    {
        Close();
        DetachWindowHooks();
    }
}
