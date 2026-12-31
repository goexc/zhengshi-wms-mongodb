using Avalonia.Controls;

namespace ZhengshiWMS.Linux.App.Modules.Plan;

public partial class PlanEditWindow : Window
{
    public PlanEditWindow() => InitializeComponent();

    public PlanEditWindow(PlanEditViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.RequestClose += result => Close(result);
        Opened += async (_, _) => await vm.InitializeAsync();
    }
}
