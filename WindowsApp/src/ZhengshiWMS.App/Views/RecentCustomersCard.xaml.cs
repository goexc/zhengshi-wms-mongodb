using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Views;

public partial class RecentCustomersCard : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(
            nameof(ItemsSource),
            typeof(IEnumerable),
            typeof(RecentCustomersCard),
            new PropertyMetadata(null, OnItemsSourceChanged));

    public static readonly DependencyProperty HasItemsProperty =
        DependencyProperty.Register(
            nameof(HasItems),
            typeof(bool),
            typeof(RecentCustomersCard),
            new PropertyMetadata(false));

    public static readonly DependencyProperty IsLoadingProperty =
        DependencyProperty.Register(
            nameof(IsLoading),
            typeof(bool),
            typeof(RecentCustomersCard),
            new PropertyMetadata(false));

    public static readonly DependencyProperty LoadFailedProperty =
        DependencyProperty.Register(
            nameof(LoadFailed),
            typeof(bool),
            typeof(RecentCustomersCard),
            new PropertyMetadata(false));

    public static readonly DependencyProperty CanSelectProperty =
        DependencyProperty.Register(
            nameof(CanSelect),
            typeof(bool),
            typeof(RecentCustomersCard),
            new PropertyMetadata(true));

    public static readonly DependencyProperty SelectCommandProperty =
        DependencyProperty.Register(
            nameof(SelectCommand),
            typeof(ICommand),
            typeof(RecentCustomersCard),
            new PropertyMetadata(null));

    public static readonly DependencyProperty RefreshCommandProperty =
        DependencyProperty.Register(
            nameof(RefreshCommand),
            typeof(ICommand),
            typeof(RecentCustomersCard),
            new PropertyMetadata(null));

    private INotifyCollectionChanged? _subscribedCollection;

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public bool HasItems
    {
        get => (bool)GetValue(HasItemsProperty);
        private set => SetValue(HasItemsProperty, value);
    }

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    public bool LoadFailed
    {
        get => (bool)GetValue(LoadFailedProperty);
        set => SetValue(LoadFailedProperty, value);
    }

    public bool CanSelect
    {
        get => (bool)GetValue(CanSelectProperty);
        set => SetValue(CanSelectProperty, value);
    }

    public ICommand? SelectCommand
    {
        get => (ICommand?)GetValue(SelectCommandProperty);
        set => SetValue(SelectCommandProperty, value);
    }

    public ICommand? RefreshCommand
    {
        get => (ICommand?)GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    public RecentCustomersCard()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_subscribedCollection is null && ItemsSource is INotifyCollectionChanged observable)
        {
            _subscribedCollection = observable;
            observable.CollectionChanged += OnCollectionChanged;
        }
        UpdateHasItems();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribedCollection is not null)
        {
            _subscribedCollection.CollectionChanged -= OnCollectionChanged;
            _subscribedCollection = null;
        }
    }

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (RecentCustomersCard)d;
        if (control._subscribedCollection is not null)
        {
            control._subscribedCollection.CollectionChanged -= control.OnCollectionChanged;
            control._subscribedCollection = null;
        }
        if (e.NewValue is INotifyCollectionChanged observable)
        {
            control._subscribedCollection = observable;
            observable.CollectionChanged += control.OnCollectionChanged;
        }
        control.UpdateHasItems();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateHasItems();
    }

    private void UpdateHasItems()
    {
        if (ItemsSource is null)
        {
            HasItems = false;
            return;
        }
        var enumerator = ItemsSource.GetEnumerator();
        try
        {
            HasItems = enumerator.MoveNext();
        }
        finally
        {
            (enumerator as IDisposable)?.Dispose();
        }
    }
}
