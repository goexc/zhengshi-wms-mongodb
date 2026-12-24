using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Infrastructure.Printing;

namespace ZhengshiWMS.App.Views;

public partial class AttachmentViewerWindow : FluentWindow
{
    private readonly IWmsApiClient _apiClient;
    private readonly IReadOnlyList<string> _references;
    private int _index;
    private CancellationTokenSource? _cts;

    public AttachmentViewerWindow(IWmsApiClient apiClient, string title, IReadOnlyList<string> references)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _references = references;
        Title = title;
        TitleBarCtrl.Title = title;

        Loaded += async (_, _) => await LoadCurrentAsync();
        Closed += (_, _) => { _cts?.Cancel(); _cts?.Dispose(); };
    }

    private async Task LoadCurrentAsync()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        if (_references.Count == 0)
        {
            IndexText.Text = "0 / 0";
            StatusText.Text = "没有附件可预览。";
            PrevBtn.IsEnabled = false;
            NextBtn.IsEnabled = false;
            return;
        }

        _index = Math.Clamp(_index, 0, _references.Count - 1);
        IndexText.Text = $"{_index + 1} / {_references.Count}";
        PrevBtn.IsEnabled = _index > 0;
        NextBtn.IsEnabled = _index < _references.Count - 1;
        PreviewImage.Source = null;
        StatusText.Text = "正在加载线上回单图片……";

        try
        {
            var bytes = await _apiClient.DownloadImageAsync(_references[_index], ct);
            if (ct.IsCancellationRequested) return;
            PreviewImage.Source = QrCodeHelper.DecodeBitmapSource(bytes);
            StatusText.Text = _references[_index];
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            StatusText.Text = $"加载图片失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    private async void OnPrevClick(object sender, RoutedEventArgs e)
    {
        if (_index <= 0) return;
        _index--;
        await LoadCurrentAsync();
    }

    private async void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (_index >= _references.Count - 1) return;
        _index++;
        await LoadCurrentAsync();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
