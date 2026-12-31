using Avalonia.Controls;
using Avalonia.Input;
using ZhengshiWMS.Linux.App.ViewModels;

namespace ZhengshiWMS.Linux.App.Views;

public partial class Phase0DiagnosticsWindow : Window
{
    public Phase0DiagnosticsWindow()
    {
        InitializeComponent();
    }

    public Phase0DiagnosticsWindow(Phase0DiagnosticsViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    private void ScanBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is Phase0DiagnosticsViewModel vm)
        {
            vm.TriggerScanLookupCommand.Execute(null);
            if (sender is TextBox tb)
            {
                tb.SelectAll();
            }
            e.Handled = true;
        }
    }
}
