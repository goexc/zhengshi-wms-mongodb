using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.App.Views;

public partial class AttachmentViewerWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private readonly IReadOnlyList<string> _references;
    private readonly int _startIndex;

    public AttachmentViewerWindow(IWmsApiClient apiClient, string title, IReadOnlyList<string> references, int startIndex = 0)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _references = references;
        _startIndex = startIndex;
        Title = title;
        TitleBarCtrl.Title = title;

        Loaded += async (_, _) => await ZoomViewer.LoadReferencesAsync(_apiClient, _references, _startIndex);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
