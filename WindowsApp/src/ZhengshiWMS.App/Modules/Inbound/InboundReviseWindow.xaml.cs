using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundReviseWindow : FluentWindow
{
    private readonly InboundReviseViewModel _viewModel;
    private bool _isClosed;

    public InboundReviseWindow(InboundReviseViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.SavedSucceeded += OnSavedSucceeded;
        Closed += OnWindowClosed;
    }

    private void OnSavedSucceeded() { if (!_isClosed) DialogWindowHelper.SafeClose(this, true); }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _viewModel.SavedSucceeded -= OnSavedSucceeded;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_viewModel.IsSaving)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsSaving) return;
        DialogWindowHelper.SafeClose(this, false);
    }
}
