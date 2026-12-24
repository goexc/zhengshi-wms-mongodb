using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.ViewModels;

namespace ZhengshiWMS.App.Views;

public partial class ConfirmReceiptWindow : FluentWindow
{
    private readonly ConfirmReceiptViewModel _vm;

    public ConfirmReceiptWindow(ConfirmReceiptViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = _vm;
        _vm.RequestClose += accepted =>
        {
            DialogResult = accepted;
            Close();
        };
        Loaded += async (_, _) => await _vm.InitializeAsync();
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
