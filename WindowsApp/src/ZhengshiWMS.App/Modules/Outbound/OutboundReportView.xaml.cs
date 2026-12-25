using System.Windows;
using System.Windows.Controls;

namespace ZhengshiWMS.App.Modules.Outbound;

public partial class OutboundReportView : UserControl
{
    public OutboundReportView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => ApplyPriceColumnVisibility();
    }

    private void ApplyPriceColumnVisibility()
    {
        if (DataContext is OutboundReportViewModel vm)
        {
            var vis = vm.CanViewPrice ? Visibility.Visible : Visibility.Collapsed;
            MatPriceCol.Visibility = vis;
            MatAmtCol.Visibility = vis;
            MatGroupAmtCol.Visibility = vis;

            OrdPriceCol.Visibility = vis;
            OrdAmtCol.Visibility = vis;
            OrdGroupAmtCol.Visibility = vis;
        }
    }
}
