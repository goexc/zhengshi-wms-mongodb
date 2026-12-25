using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Finance;

public partial class FinanceDocumentEditorWindow : FluentWindow
{
    private readonly FinanceDocumentEditorViewModel _vm;
    private bool _savedOk;
    private bool _isClosed;

    public FinanceDocumentEditorWindow(FinanceDocumentEditorViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
        AttachMgr.FilesDropped += OnFilesDropped;
        _vm.Saved += OnSaved;
        Closed += OnWindowClosed;
        Loaded += async (_, _) =>
        {
            try
            {
                await _vm.InitializeAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) _vm.ErrorMessage = $"加载选项失败：{ex.Message}";
            }
        };
    }

    private async void OnFilesDropped(IReadOnlyList<string> files)
    {
        try
        {
            await _vm.UploadFilesAsync(files);
        }
        catch (Exception ex)
        {
            if (!_isClosed) _vm.ErrorMessage = $"附件上传失败：{ex.Message}";
        }
    }

    private void OnSaved()
    {
        if (_isClosed) return;
        _savedOk = true;
        DialogWindowHelper.SafeClose(this, true);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        AttachMgr.FilesDropped -= OnFilesDropped;
        _vm.Saved -= OnSaved;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_vm.IsBusy || _vm.IsUncertainLocked) return;
        DialogWindowHelper.SafeClose(this, false);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_vm.IsBusy)
        {
            e.Cancel = true;
            return;
        }
        if (!_savedOk && _vm.IsUncertainLocked)
        {
            var res = System.Windows.MessageBox.Show(
                this,
                "上次提交结果尚未确认，直接关闭将丢失本次防重重试上下文。\r\n确定关闭窗口吗？关闭后请务必刷新列表核对是否已保存。",
                "提交结果未确认",
                System.Windows.MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (res != System.Windows.MessageBoxResult.Yes)
            {
                e.Cancel = true;
            }
        }
    }
}
