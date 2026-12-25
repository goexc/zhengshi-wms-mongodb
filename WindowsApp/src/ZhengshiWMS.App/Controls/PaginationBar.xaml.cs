using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Controls;

public partial class PaginationBar : UserControl
{
    private bool _suppressSizeEvent;

    public static readonly DependencyProperty TotalCountProperty =
        DependencyProperty.Register(nameof(TotalCount), typeof(long), typeof(PaginationBar),
            new PropertyMetadata(0L, OnPagingPropertyChanged));

    public static readonly DependencyProperty PageProperty =
        DependencyProperty.Register(nameof(Page), typeof(int), typeof(PaginationBar),
            new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPagingPropertyChanged));

    public static readonly DependencyProperty PageSizeProperty =
        DependencyProperty.Register(nameof(PageSize), typeof(int), typeof(PaginationBar),
            new FrameworkPropertyMetadata(20, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnPagingPropertyChanged));

    public static readonly DependencyProperty IsBusyProperty =
        DependencyProperty.Register(nameof(IsBusy), typeof(bool), typeof(PaginationBar),
            new PropertyMetadata(false, OnPagingPropertyChanged));

    public static readonly DependencyProperty PageChangedCommandProperty =
        DependencyProperty.Register(nameof(PageChangedCommand), typeof(ICommand), typeof(PaginationBar),
            new PropertyMetadata(null));

    public static readonly DependencyProperty PageSizeOptionsProperty =
        DependencyProperty.Register(nameof(PageSizeOptions), typeof(IReadOnlyList<int>), typeof(PaginationBar),
            new PropertyMetadata(new[] { 10, 20, 50, 100 }, OnOptionsChanged));

    public event Action<int, int>? PageChanged;

    public long TotalCount
    {
        get => (long)GetValue(TotalCountProperty);
        set => SetValue(TotalCountProperty, value);
    }

    public int Page
    {
        get => (int)GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    public int PageSize
    {
        get => (int)GetValue(PageSizeProperty);
        set => SetValue(PageSizeProperty, value);
    }

    public bool IsBusy
    {
        get => (bool)GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    public ICommand? PageChangedCommand
    {
        get => (ICommand?)GetValue(PageChangedCommandProperty);
        set => SetValue(PageChangedCommandProperty, value);
    }

    public IReadOnlyList<int> PageSizeOptions
    {
        get => (IReadOnlyList<int>)GetValue(PageSizeOptionsProperty);
        set => SetValue(PageSizeOptionsProperty, value);
    }

    public int TotalPages
    {
        get
        {
            var size = Math.Max(1, PageSize);
            return Math.Max(1, (int)Math.Ceiling(TotalCount / (double)size));
        }
    }

    public PaginationBar()
    {
        InitializeComponent();
        SyncPageSizeOptions();
        RefreshVisualState();
    }

    private static void OnPagingPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PaginationBar bar)
        {
            bar.RefreshVisualState();
        }
    }

    private static void OnOptionsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PaginationBar bar)
        {
            bar.SyncPageSizeOptions();
            bar.RefreshVisualState();
        }
    }

    private void SyncPageSizeOptions()
    {
        _suppressSizeEvent = true;
        try
        {
            var opts = PageSizeOptions is { Count: > 0 } ? PageSizeOptions : [10, 20, 50, 100];
            PageSizeCombo.ItemsSource = opts;
            PageSizeCombo.SelectedItem = opts.Contains(PageSize) ? PageSize : opts[0];
        }
        finally
        {
            _suppressSizeEvent = false;
        }
    }

    private void RefreshVisualState()
    {
        var current = Math.Clamp(Page, 1, TotalPages);
        TotalSummaryText.Text = $"共 {TotalCount:N0} 条";
        PageIndicatorText.Text = $"第 {current} / {TotalPages} 页";
        PrevBtn.IsEnabled = !IsBusy && current > 1;
        NextBtn.IsEnabled = !IsBusy && current < TotalPages;
        PageSizeCombo.IsEnabled = !IsBusy;
        JumpInput.IsEnabled = !IsBusy;
        JumpBtn.IsEnabled = !IsBusy;

        _suppressSizeEvent = true;
        try
        {
            if (PageSizeCombo.ItemsSource is IEnumerable<int> opts && opts.Contains(PageSize))
            {
                PageSizeCombo.SelectedItem = PageSize;
            }
        }
        finally
        {
            _suppressSizeEvent = false;
        }
    }

    private void NotifyPageChanged(int targetPage, int targetSize)
    {
        Page = Math.Clamp(targetPage, 1, Math.Max(1, (int)Math.Ceiling(TotalCount / (double)Math.Max(1, targetSize))));
        PageSize = Math.Max(1, targetSize);
        RefreshVisualState();
        PageChanged?.Invoke(Page, PageSize);
        if (PageChangedCommand?.CanExecute(null) == true)
        {
            PageChangedCommand.Execute(null);
        }
    }

    private void OnPrevClick(object sender, RoutedEventArgs e)
    {
        if (Page > 1)
        {
            NotifyPageChanged(Page - 1, PageSize);
        }
    }

    private void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (Page < TotalPages)
        {
            NotifyPageChanged(Page + 1, PageSize);
        }
    }

    private void OnPageSizeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSizeEvent || PageSizeCombo.SelectedItem is not int newSize || newSize == PageSize)
        {
            return;
        }
        NotifyPageChanged(1, newSize);
    }

    private void OnJumpInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            JumpToInputPage();
            e.Handled = true;
        }
    }

    private void OnJumpClick(object sender, RoutedEventArgs e) => JumpToInputPage();

    private void JumpToInputPage()
    {
        if (IsBusy) return;
        if (int.TryParse(JumpInput.Text?.Trim(), out var target) && target >= 1)
        {
            JumpInput.Clear();
            NotifyPageChanged(Math.Clamp(target, 1, TotalPages), PageSize);
        }
    }
}
