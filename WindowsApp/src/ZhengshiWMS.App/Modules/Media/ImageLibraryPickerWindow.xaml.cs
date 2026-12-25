using System.ComponentModel;
using System.Windows.Input;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Media;

public partial class ImageLibraryPickerWindow : FluentWindow
{
    private readonly ImageLibraryPickerViewModel _vm;
    private bool _isClosed;

    public ImageLibraryPickerWindow(ImageLibraryPickerViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
        Pager.PageSizeOptions = [12, 20, 30, 40];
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
                if (!_isClosed) _vm.StatusMessage = $"加载素材库失败：{ex.Message}";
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
        if (_vm.IsUploading)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _ = _vm.QueryAsync();
            e.Handled = true;
        }
    }

    private void OnPageChanged(int page, int size)
    {
        _vm.PageSize = size;
        _ = _vm.LoadPageAsync(page);
    }
}
