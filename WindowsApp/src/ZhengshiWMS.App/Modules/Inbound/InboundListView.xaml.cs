using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Inbound;

public partial class InboundListView : UserControl
{
    private InboundListViewModel? _boundVm;

    public InboundListView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => AttachVm(e.NewValue as InboundListViewModel);
        Loaded += (_, _) => AttachVm(DataContext as InboundListViewModel);
        Unloaded += (_, _) => DetachVm();
    }

    private void AttachVm(InboundListViewModel? vm)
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
        if (e.Key == Key.Enter && DataContext is InboundListViewModel vm)
        {
            vm.ScanLookupCommand.Execute(null);
            ScanInputBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is InboundListViewModel vm)
        {
            vm.QueryCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnPageChanged(int page, int pageSize)
    {
        if (DataContext is InboundListViewModel vm)
        {
            _ = vm.ChangePageAsync(page, pageSize);
        }
    }
}
