using System.ComponentModel;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Acl;

public partial class AppVersionEditorWindow : FluentWindow
{
    private readonly AppVersionEditorViewModel _vm;
    private bool _isClosed;

    public AppVersionEditorWindow(AppVersionEditorViewModel viewModel)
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
        if (_vm.IsUploading || _vm.IsSaving)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }
}
