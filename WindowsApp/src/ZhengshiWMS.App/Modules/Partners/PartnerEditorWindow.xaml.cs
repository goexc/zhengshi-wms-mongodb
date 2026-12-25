using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Services;

namespace ZhengshiWMS.App.Modules.Partners;

public partial class PartnerEditorWindow : FluentWindow
{
    private readonly PartnerEditorViewModel _vm;
    private bool _isClosed;

    public PartnerEditorWindow(PartnerEditorViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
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
                if (!_isClosed) _vm.ErrorMessage = $"加载基础选项失败：{ex.Message}";
            }
        };
    }

    private void OnSaved()
    {
        if (_isClosed) return;
        DialogWindowHelper.SafeClose(this, true);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _vm.Saved -= OnSaved;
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

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_vm.IsBusy) return;
        DialogWindowHelper.SafeClose(this, false);
    }
}
