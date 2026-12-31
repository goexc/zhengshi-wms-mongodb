using Avalonia.Controls;
using Avalonia.Interactivity;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.Linux.App.Views.Dialogs;

public partial class DocumentLockWindow : Window
{
    private readonly IReadOnlyList<string> _ids = [];
    private readonly bool _isUnlock;
    private readonly Func<DocumentLockRequest, CancellationToken, Task>? _submitAction;
    private bool _isSubmitting;

    public DocumentLockWindow()
    {
        InitializeComponent();
    }

    public DocumentLockWindow(
        string docLabel,
        IReadOnlyList<string> ids,
        IReadOnlyList<string> codes,
        bool isUnlock,
        Func<DocumentLockRequest, CancellationToken, Task> submitAction) : this()
    {
        _ids = ids;
        _isUnlock = isUnlock;
        _submitAction = submitAction;

        Title = isUnlock ? $"解锁{docLabel}" : $"锁定{docLabel}";
        TitleText.Text = isUnlock ? $"授权解锁{docLabel}" : $"设置{docLabel}财务轻锁";
        TargetSummaryText.Text = $"目标单据：{string.Join("、", codes)}";
        RemarkLabel.Text = isUnlock ? "解锁原因（必填，写入审计记录）" : "锁定备注（可选）";
        SubmitBtn.Content = isUnlock ? "确认解锁" : "确认锁定";

        if (isUnlock)
        {
            FlagReconciled.IsChecked = true;
            FlagInvoiced.IsChecked = true;
            FlagSettled.IsChecked = true;
        }
    }

    private async void Submit_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_isSubmitting || _submitAction is null) return;
        ErrorText.IsVisible = false;

        var flags = new List<string>();
        if (FlagReconciled.IsChecked == true) flags.Add("reconciled");
        if (FlagInvoiced.IsChecked == true) flags.Add("invoiced");
        if (FlagSettled.IsChecked == true) flags.Add("settled");

        if (flags.Count == 0)
        {
            ShowErr("请至少勾选一种锁类型。");
            return;
        }

        var remark = (RemarkBox.Text ?? string.Empty).Trim();
        if (_isUnlock && string.IsNullOrEmpty(remark))
        {
            ShowErr("解锁操作必须填写明确原因。");
            RemarkBox.Focus();
            return;
        }

        _isSubmitting = true;
        SubmitBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;
        try
        {
            await _submitAction(new DocumentLockRequest
            {
                Ids = _ids.ToList(),
                Action = _isUnlock ? "unlock" : "lock",
                Flags = flags,
                Remark = string.IsNullOrEmpty(remark) ? null : remark
            }, CancellationToken.None);
            Close(true);
        }
        catch (Exception ex)
        {
            ShowErr($"提交失败：{ApiErrorFormatter.Format(ex)}");
        }
        finally
        {
            _isSubmitting = false;
            SubmitBtn.IsEnabled = true;
            CancelBtn.IsEnabled = true;
        }
    }

    private void ShowErr(string msg)
    {
        ErrorText.Text = msg;
        ErrorText.IsVisible = true;
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!_isSubmitting) Close(false);
    }
}
