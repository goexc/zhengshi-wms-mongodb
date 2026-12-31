using Avalonia.Controls;
using Avalonia.Input;
using ZhengshiWMS.Linux.App.ViewModels;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class QuickSearchWindow : Window
{
    public QuickSearchWindow()
    {
        InitializeComponent();
    }

    public QuickSearchWindow(QuickSearchViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.RequestClose += route => Close(route);
        Opened += (_, _) => SearchBox.Focus();
    }

    private void SearchBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not QuickSearchViewModel vm) return;
        if (e.Key == Key.Enter)
        {
            vm.ConfirmSelectionCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void List_OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is QuickSearchViewModel vm)
        {
            vm.ConfirmSelectionCommand.Execute(null);
        }
    }
}
