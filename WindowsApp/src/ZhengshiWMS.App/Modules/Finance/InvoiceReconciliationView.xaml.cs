using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Finance;

public partial class InvoiceReconciliationView : UserControl
{
    private InvoiceReconciliationViewModel? _vm;

    public InvoiceReconciliationView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }
        _vm = DataContext as InvoiceReconciliationViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            ApplyDynamicColumns();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(InvoiceReconciliationViewModel.Side) or nameof(InvoiceReconciliationViewModel.PartnerColumnHeader))
        {
            ApplyDynamicColumns();
        }
    }

    private void ApplyDynamicColumns()
    {
        if (_vm is null) return;
        PartnerNameCol.Header = _vm.PartnerColumnHeader;
        OpeningActionCol.Visibility = _vm.CanEditOpening ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm is not null)
        {
            _ = _vm.LoadAsync();
            e.Handled = true;
        }
    }

    private void OnAutoReloadFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && _vm is not null)
        {
            _ = _vm.LoadAsync();
        }
    }

    private void OnOnlyNonzeroChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && _vm is not null)
        {
            _ = _vm.LoadAsync();
        }
    }
}
