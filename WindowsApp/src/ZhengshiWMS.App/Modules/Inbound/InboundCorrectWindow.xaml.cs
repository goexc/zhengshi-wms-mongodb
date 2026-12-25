using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundCorrectWindow : FluentWindow
{
    private readonly InboundCorrectViewModel _viewModel;
    private bool _isClosed;

    public InboundCorrectWindow(InboundCorrectViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.SavedSucceeded += OnSavedSucceeded;
        Closed += OnWindowClosed;
        Loaded += async (_, _) =>
        {
            try
            {
                await _viewModel.InitializeAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) _viewModel.ErrorMessage = $"加载基础资料失败：{ex.Message}";
            }
        };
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
