using Avalonia.Controls;
using Avalonia.Interactivity;
using ZhengshiWMS.Linux.App.ViewModels;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class DeliveryPrintPreviewWindow : Window
{
    public DeliveryPrintPreviewWindow()
    {
        InitializeComponent();
    }

    public DeliveryPrintPreviewWindow(DeliveryPrintPreviewViewModel viewModel) : this()
    {
        DataContext = viewModel;
        Closed += (_, _) => viewModel.Dispose();
    }

    private void Close_OnClick(object? sender, RoutedEventArgs e) => Close();
}
