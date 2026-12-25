using System.Windows.Controls;

namespace ZhengshiWMS.App.Modules.Plan;

public partial class PlanListView : UserControl
{
    public PlanListView()
    {
        InitializeComponent();
        Pager.PageSizeOptions = [10, 20, 50];
    }

    private void OnPageChanged(int page, int size)
    {
        if (DataContext is PlanListViewModel vm)
        {
            vm.PageSize = Math.Clamp(size, 5, 50);
            _ = vm.LoadPageAsync(page);
        }
    }
}
