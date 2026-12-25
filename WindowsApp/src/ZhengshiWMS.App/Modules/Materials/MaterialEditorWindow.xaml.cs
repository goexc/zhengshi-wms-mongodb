using System.ComponentModel;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Materials;

public partial class MaterialEditorWindow : FluentWindow
{
    private readonly MaterialEditorViewModel _vm;
    private bool _isClosed;

    public MaterialEditorWindow(MaterialEditorViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
        _vm.CloseRequested += OnCloseRequested;
        Closed += OnWindowClosed;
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
