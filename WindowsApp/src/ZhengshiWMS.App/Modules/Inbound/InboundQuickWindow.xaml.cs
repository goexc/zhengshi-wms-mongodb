using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundQuickWindow : FluentWindow
{
    private readonly InboundQuickViewModel _vm;
    private bool _isClosed;

    public string CreatedCode { get; private set; } = string.Empty;

    public InboundQuickWindow(InboundQuickViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;

        AnnexManager.FilesDropped += OnFilesDropped;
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
                if (!_isClosed) _vm.ErrorMessage = $"加载基础资料失败：{ex.Message}";
            }
        };
    }

    private async void OnFilesDropped(IReadOnlyList<string> files)
    {
        try
        {
            await _vm.HandleDroppedFilesAsync(files);
        }
        catch (Exception ex)
        {
            if (!_isClosed) _vm.ErrorMessage = $"上传拖拽图片失败：{ex.Message}";
        }
    }

    private void OnSavedSucceeded(string code)
    {
        if (_isClosed) return;
        CreatedCode = code;
        DialogWindowHelper.SafeClose(this, true);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        AnnexManager.FilesDropped -= OnFilesDropped;
        _vm.SavedSucceeded -= OnSavedSucceeded;
        _vm.Dispose();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_vm.IsSubmitting || _vm.IsUploading)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_vm.IsSubmitting || _vm.IsUploading) return;
        DialogWindowHelper.SafeClose(this, false);
    }
}
