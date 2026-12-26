using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ZhengshiWMS.App.ViewModels;

namespace ZhengshiWMS.App.Views;

public partial class OutboundListView : UserControl
{
    private OutboundListViewModel? _boundVm;

    public OutboundListView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => AttachVm(e.NewValue as OutboundListViewModel);
        Loaded += (_, _) => AttachVm(DataContext as OutboundListViewModel);
        Unloaded += (_, _) => DetachVm();
    }

    private void AttachVm(OutboundListViewModel? vm)
    {
        if (ReferenceEquals(_boundVm, vm)) return;
        DetachVm();
        if (vm is not null)
        {
            _boundVm = vm;
            _boundVm.PageReloaded += OnPageReloaded;
        }
    }

    private void DetachVm()
    {
        if (_boundVm is not null)
        {
            _boundVm.PageReloaded -= OnPageReloaded;
            _boundVm = null;
        }
    }

    private void OnPageReloaded()
    {
        PageScrollViewer?.ScrollToTop();
    }

    private void OnScanKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is OutboundListViewModel vm)
        {
            vm.ScanLookupCommand.Execute(null);
            ScanInputBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is OutboundListViewModel vm)
        {
            vm.QueryCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnPageChanged(int page, int pageSize)
    {
        if (DataContext is OutboundListViewModel vm)
        {
            _ = vm.ChangePageAsync(page, pageSize);
        }
    }
}
