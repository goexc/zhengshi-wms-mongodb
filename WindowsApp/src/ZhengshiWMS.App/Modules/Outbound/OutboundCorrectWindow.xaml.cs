using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Outbound;

public partial class OutboundCorrectWindow : FluentWindow
{
    private readonly OutboundCorrectViewModel _vm;
    private bool _isClosed;

    public OutboundCorrectWindow(OutboundCorrectViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;

        _vm.SavedSucceeded += OnSavedSucceeded;
        Closed += OnWindowClosed;

        Loaded += async (_, _) =>
        {
            try
            {
                await _vm.InitializeAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) _vm.ErrorMessage = $"加载单据失败：{ex.Message}";
            }
        };
    }

    private void OnSavedSucceeded() { if (!_isClosed) DialogWindowHelper.SafeClose(this, true); }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _vm.SavedSucceeded -= OnSavedSucceeded;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_vm.IsSaving)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_vm.IsSaving) return;
        DialogWindowHelper.SafeClose(this, false);
    }
}
