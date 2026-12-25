using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.App.Modules.Finance;

/// <summary>
/// 出库单 / 入库单通用锁定与解锁弹窗（1:1 对齐 web/src/components/Finance/DocumentLockDialog.vue）。
/// </summary>
public partial class DocumentLockWindow : FluentWindow
{
    private readonly IReadOnlyList<string> _ids;
    private readonly bool _isUnlock;
    private readonly Func<DocumentLockRequest, CancellationToken, Task> _submitAction;
    private bool _saving;

    public DocumentLockWindow(
        string docLabel,
        IReadOnlyList<string> ids,
        IReadOnlyList<string> codes,
        bool isUnlock,
        Func<DocumentLockRequest, CancellationToken, Task> submitAction)
    {
        InitializeComponent();
        _ids = ids;
        _isUnlock = isUnlock;
        _submitAction = submitAction;

        var modeText = isUnlock ? "解锁" : "锁定";
        Title = $"{modeText}{docLabel}";
        WindowTitleBar.Title = Title;

        var previewCodes = string.Join("、", codes.Take(5));
        var moreSuffix = codes.Count > 5 ? " 等" : string.Empty;
        SummaryText.Text = $"本次{modeText} {codes.Count} 张{docLabel}：{previewCodes}{moreSuffix}";

        if (isUnlock)
        {
            SummaryBanner.Background = (Brush)FindResource("AppWarningBgBrush");
            SummaryBanner.BorderBrush = (Brush)FindResource("AppWarningBorderBrush");
            SummaryText.Foreground = (Brush)FindResource("AppWarningTextBrush");
            FlagsPanel.Visibility = Visibility.Collapsed;
            RemarkLabel.Text = "解锁原因（必填，将写入审计日志）";
            SubmitBtn.Content = "确认解锁";
        }
        else
        {
            FlagsPanel.Visibility = Visibility.Visible;
            RemarkLabel.Text = "锁定备注（选填）";
            SubmitBtn.Content = "确认锁定";
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        DialogResult = false;
        Close();
    }

    private async void OnSubmitClick(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        ErrorText.Visibility = Visibility.Collapsed;

        var flags = new List<string>();
        if (!_isUnlock)
        {
            if (ChkReconciled.IsChecked == true) flags.Add("reconciled");
            if (ChkInvoiced.IsChecked == true) flags.Add("invoiced");
            if (ChkPaid.IsChecked == true) flags.Add("paid");
            if (flags.Count == 0)
            {
                ShowError("请至少选择一项锁定状态（已对账 / 已开票 / 已回款）。");
                return;
            }
        }

        var remark = RemarkBox.Text?.Trim() ?? string.Empty;
        if (_isUnlock && string.IsNullOrWhiteSpace(remark))
        {
            ShowError("授权解锁必须填写解锁原因（将写入审计日志）。");
            RemarkBox.Focus();
            return;
        }

        _saving = true;
        SubmitBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;
        try
        {
            var req = new DocumentLockRequest
            {
                Ids = _ids.ToList(),
                Action = _isUnlock ? "unlock" : "lock",
                Flags = flags,
                Remark = remark
            };
            await _submitAction(req, CancellationToken.None);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            ShowError(ApiErrorFormatter.Format(ex));
        }
        finally
        {
            _saving = false;
            SubmitBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
