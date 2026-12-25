using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Modules.Media;

public partial class ImageLibraryView : UserControl
{
    public ImageLibraryView()
    {
        InitializeComponent();
        Pager.PageSizeOptions = [20, 30, 40, 50, 100];
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is ImageLibraryViewModel vm)
        {
            _ = vm.QueryAsync();
            e.Handled = true;
        }
    }

    private void OnPageChanged(int page, int size)
    {
        if (DataContext is ImageLibraryViewModel vm)
        {
            vm.PageSize = size;
            _ = vm.LoadPageAsync(page);
        }
    }
}
