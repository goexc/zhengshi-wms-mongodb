using System.Windows;
using System.Windows.Controls;
using ZhengshiWMS.App.ViewModels;

namespace ZhengshiWMS.App.Views;

public partial class FastReceiptView : UserControl
{
    public FastReceiptView()
    {
        InitializeComponent();
    }

    private void OnAttachmentsDrop(object sender, DragEventArgs e)
    {
        if (DataContext is FastReceiptViewModel vm
            && e.Data.GetDataPresent(DataFormats.FileDrop)
            && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            vm.AddAttachmentFiles(files);
        }
    }
}
