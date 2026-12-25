using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Finance;

public partial class FinanceDocumentLedgerView : UserControl
{
    public FinanceDocumentLedgerView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (DataContext is not FinanceDocumentLedgerViewModel vm) return;

        PartnerCol.Header = vm.PartnerColumnHeader;
        NumberCol.Header = vm.NumberColumnHeader;
        PrimaryDateCol.Header = vm.PrimaryDateColumnHeader;
        MainAmountCol.Header = vm.MainAmountColumnHeader;

        var accVis = vm.IsAcceptance ? Visibility.Visible : Visibility.Collapsed;
        var invVis = vm.IsInvoice ? Visibility.Visible : Visibility.Collapsed;

        IssueDateCol.Visibility = accVis;
        DueDateCol.Visibility = accVis;
        RedemptionDateCol.Visibility = accVis;
        DueAlertCol.Visibility = accVis;

        TaxRateCol.Visibility = invVis;
        AmountExclTaxCol.Visibility = invVis;
        TaxAmountCol.Visibility = invVis;
        RelatedCodesCol.Visibility = invVis;
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is FinanceDocumentLedgerViewModel vm)
        {
            _ = vm.SearchAsync();
            e.Handled = true;
        }
    }
}
