using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;
using ZhengshiWMS.App.ViewModels;

namespace ZhengshiWMS.App.Views;

public partial class ConfirmReceiptWindow : FluentWindow
{
    private readonly ConfirmReceiptViewModel _vm;
    private bool _isClosed;

    public ConfirmReceiptWindow(ConfirmReceiptViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = _vm;
        _vm.RequestClose += OnRequestClose;
        Closed += OnWindowClosed;
        Loaded += async (_, _) =>
        {
            try
            {
                await _vm.InitializeAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed)
                {
                    _vm.StatusMessage = $"加载签收单失败：{ex.Message}";
                }
            }
        };
    }

    private void OnRequestClose(bool accepted)
    {
        if (_isClosed) return;
        DialogWindowHelper.SafeClose(this, accepted);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _vm.RequestClose -= OnRequestClose;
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

    private void OnAttachmentsDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop)
            && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _vm.AddAttachmentFiles(files);
        }
    }
}
