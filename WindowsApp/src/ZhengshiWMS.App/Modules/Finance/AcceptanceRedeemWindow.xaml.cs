using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Finance;

public partial class AcceptanceRedeemWindow : FluentWindow
{
    private readonly AcceptanceRedeemViewModel _vm;
    private bool _redeemedOk;
    private bool _isClosed;

    public AcceptanceRedeemWindow(AcceptanceRedeemViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
        AttachMgr.FilesDropped += OnFilesDropped;
        _vm.Redeemed += OnRedeemed;
        Closed += OnWindowClosed;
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

    private void OnRedeemed()
    {
        if (_isClosed) return;
        _redeemedOk = true;
        DialogWindowHelper.SafeClose(this, true);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        AttachMgr.FilesDropped -= OnFilesDropped;
        _vm.Redeemed -= OnRedeemed;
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
        if (!_redeemedOk && _vm.IsUncertainLocked)
        {
            var res = System.Windows.MessageBox.Show(
                this,
                "确认到账请求结果尚未确认，直接关闭将丢失本次防重重试凭证。\r\n确定关闭吗？关闭后请务必先刷新列表核对承兑状态与客户应收余额。",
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
