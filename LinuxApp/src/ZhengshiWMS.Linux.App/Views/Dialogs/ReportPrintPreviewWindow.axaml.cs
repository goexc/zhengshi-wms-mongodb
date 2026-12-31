using Avalonia.Controls;
using Avalonia.Interactivity;
using ZhengshiWMS.Linux.App.ViewModels;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class ReportPrintPreviewWindow : Window
{
    public ReportPrintPreviewWindow()
    {
        InitializeComponent();
    }

    public ReportPrintPreviewWindow(ReportPrintPreviewViewModel viewModel) : this()
    {
        DataContext = viewModel;
        Closed += (_, _) => viewModel.Dispose();
    }

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();
}
