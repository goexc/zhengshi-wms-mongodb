using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;

namespace ZhengshiWMS.App.Modules.Partners;

public partial class PartnerTransactionWindow : FluentWindow
{
    private readonly PartnerTransactionViewModel _vm;
    private bool _isClosed;

    public PartnerTransactionWindow(PartnerTransactionViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
        AttachMgr.FilesDropped += OnFilesDropped;
        Closed += OnWindowClosed;
        Loaded += async (_, _) =>
        {
            try
            {
                await _vm.InitializeAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) _vm.ErrorMessage = $"加载流水失败：{ex.Message}";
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
            if (!_isClosed) _vm.FormError = $"附件上传失败：{ex.Message}";
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        AttachMgr.FilesDropped -= OnFilesDropped;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        if (_vm.IsSubmitting) return;
        Close();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_vm.IsSubmitting)
        {
            e.Cancel = true;
            return;
        }
        if (_vm.IsUncertainLocked)
        {
            var res = System.Windows.MessageBox.Show(
                this,
                "当前记账请求已提交但结果尚未确认，直接关闭可能无法沿用防重凭证。\r\n确定放弃并关闭窗口吗？关闭后请务必刷新核对流水，切勿重复记账。",
                "提交结果未确认",
                System.Windows.MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (res != System.Windows.MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }
        try
        {
            DialogResult = _vm.HasDataChanged;
        }
        catch (InvalidOperationException)
        {
        }
    }
}
