using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Api;

namespace ZhengshiWMS.App.Views;

public partial class AttachmentViewerWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private readonly IReadOnlyList<string> _references;

    public AttachmentViewerWindow(IWmsApiClient apiClient, string title, IReadOnlyList<string> references)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _references = references;
        Title = title;
        TitleBarCtrl.Title = title;

        Loaded += async (_, _) => await ZoomViewer.LoadReferencesAsync(_apiClient, _references);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
