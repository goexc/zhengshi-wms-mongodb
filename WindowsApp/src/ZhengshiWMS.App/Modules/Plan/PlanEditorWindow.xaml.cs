using System.ComponentModel;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Plan;

public partial class PlanEditorWindow : FluentWindow
{
    private readonly PlanEditorViewModel _vm;
    private bool _isClosed;

    public PlanEditorWindow(PlanEditorViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
        _vm.CloseRequested += OnCloseRequested;
        Closed += OnWindowClosed;
        Loaded += async (_, _) =>
        {
            try
            {
                await _vm.InitializeAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) _vm.ErrorMessage = $"加载基础资料失败：{ex.Message}";
            }
        };
    }

    private void OnCloseRequested(bool ok)
    {
        if (_isClosed) return;
        DialogWindowHelper.SafeClose(this, ok);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _vm.CloseRequested -= OnCloseRequested;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_vm.IsBusy)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }
}
