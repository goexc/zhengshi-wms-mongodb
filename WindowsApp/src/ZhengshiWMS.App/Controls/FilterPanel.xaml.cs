using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Controls;

public partial class FilterPanel : UserControl
{
    public static readonly DependencyProperty PrimaryContentProperty =
        DependencyProperty.Register(nameof(PrimaryContent), typeof(object), typeof(FilterPanel), new PropertyMetadata(null));

    public static readonly DependencyProperty AdvancedContentProperty =
        DependencyProperty.Register(nameof(AdvancedContent), typeof(object), typeof(FilterPanel),
            new PropertyMetadata(null, OnVisualStateChanged));

    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.Register(nameof(IsExpanded), typeof(bool), typeof(FilterPanel),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnVisualStateChanged));

    public static readonly DependencyProperty SearchCommandProperty =
        DependencyProperty.Register(nameof(SearchCommand), typeof(ICommand), typeof(FilterPanel), new PropertyMetadata(null));

    public static readonly DependencyProperty ResetCommandProperty =
        DependencyProperty.Register(nameof(ResetCommand), typeof(ICommand), typeof(FilterPanel), new PropertyMetadata(null));

    public object? PrimaryContent
    {
        get => GetValue(PrimaryContentProperty);
        set => SetValue(PrimaryContentProperty, value);
    }

    public object? AdvancedContent
    {
        get => GetValue(AdvancedContentProperty);
        set => SetValue(AdvancedContentProperty, value);
    }

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public ICommand? SearchCommand
    {
        get => (ICommand?)GetValue(SearchCommandProperty);
        set => SetValue(SearchCommandProperty, value);
    }

    public ICommand? ResetCommand
    {
        get => (ICommand?)GetValue(ResetCommandProperty);
        set => SetValue(ResetCommandProperty, value);
    }

    public FilterPanel()
    {
        InitializeComponent();
        UpdateAdvancedVisibility();
    }

    private static void OnVisualStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FilterPanel panel)
        {
            panel.UpdateAdvancedVisibility();
        }
    }

    private void UpdateAdvancedVisibility()
    {
        var hasAdvanced = AdvancedContent is not null;
        ToggleAdvancedBtn.Visibility = hasAdvanced ? Visibility.Visible : Visibility.Collapsed;
        ToggleAdvancedBtn.Content = IsExpanded ? "收起筛选" : "更多筛选";
        AdvancedHost.Visibility = hasAdvanced && IsExpanded ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnToggleAdvancedClick(object sender, RoutedEventArgs e)
    {
        IsExpanded = !IsExpanded;
    }
}
