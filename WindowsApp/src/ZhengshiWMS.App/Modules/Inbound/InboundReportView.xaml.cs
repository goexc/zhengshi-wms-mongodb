using System.Windows;
using System.Windows.Controls;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundReportView : UserControl
{
    public InboundReportView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => ApplyPriceColumnVisibility();
    }

    private void ApplyPriceColumnVisibility()
    {
        if (DataContext is InboundReportViewModel vm)
        {
            var vis = vm.CanViewPrice ? Visibility.Visible : Visibility.Collapsed;
            MatPriceCol.Visibility = vis;
            MatTaxCol.Visibility = vis;
            MatAmtCol.Visibility = vis;
            MatGroupAmtCol.Visibility = vis;
            MatBillCol.Visibility = vis;

            OrdPriceCol.Visibility = vis;
            OrdTaxCol.Visibility = vis;
            OrdAmtCol.Visibility = vis;
            OrdGroupAmtCol.Visibility = vis;
            OrdBillCol.Visibility = vis;
        }
    }
}
