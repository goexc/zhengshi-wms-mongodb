using Avalonia.Controls;
using Avalonia.Input;
using ZhengshiWMS.Linux.App.ViewModels;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class MaterialPickerWindow : Window
{
    public MaterialPickerWindow()
    {
        InitializeComponent();
    }

    public MaterialPickerWindow(MaterialPickerViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.RequestClose += result => Close(result);
        Opened += async (_, _) => await viewModel.InitializeAsync();
    }

    private void Filter_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MaterialPickerViewModel vm)
        {
            vm.SearchCommand.Execute(null);
            e.Handled = true;
        }
    }
}
