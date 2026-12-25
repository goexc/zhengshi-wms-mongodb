using System.ComponentModel;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Materials;

public partial class MaterialQuoteEditorWindow : FluentWindow
{
    private readonly MaterialQuoteEditorViewModel _vm;
    private bool _isClosed;

    public MaterialQuoteEditorWindow(MaterialQuoteEditorViewModel viewModel)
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
                if (!_isClosed) _vm.ErrorMessage = $"加载报价单失败：{ex.Message}";
            }
        };
    }

    private void OnCloseRequested(bool hasChanges)
    {
        if (_isClosed) return;
        DialogWindowHelper.SafeClose(this, hasChanges);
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
