using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Modules.Materials;

public partial class RebuildTaskWindow : FluentWindow
{
    private sealed record RebuildHistoryRow(
        string StatusLabel,
        long OrderCount,
        long DeliveryCount,
        string CreatorName,
        string CreatedAtText,
        string FinishedAtText,
        string SummaryMessage);

    private readonly IWmsApiClient _apiClient;
    private readonly Action<MaterialDeliveryRebuildTask?>? _onTaskRefreshed;
    private bool _isClosed;

    public RebuildTaskWindow(
        IWmsApiClient apiClient,
        MaterialDeliveryRebuildTask? initialTask,
        Action<MaterialDeliveryRebuildTask?>? onTaskRefreshed = null)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _onTaskRefreshed = onTaskRefreshed;
        RenderLatest(initialTask);
        Closed += (_, _) => _isClosed = true;
        Loaded += async (_, _) =>
        {
            try
            {
                await RefreshAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) MessageText.Text = $"刷新任务失败：{ApiErrorFormatter.Format(ex)}";
            }
        };
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            if (!_isClosed) MessageText.Text = $"刷新任务失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    private async Task RefreshAsync()
    {
        if (_isClosed) return;
        RefreshBtn.IsEnabled = false;
        try
        {
            var latestTask = await _apiClient.GetLatestMaterialDeliveryRebuildTaskAsync();
            if (_isClosed) return;
            RenderLatest(latestTask);
            _onTaskRefreshed?.Invoke(latestTask);

            var history = await _apiClient.GetMaterialDeliveryRebuildTasksAsync(page: 1, size: 20);
            if (_isClosed) return;
            HistoryGrid.ItemsSource = history.List
                .Select(t => new RebuildHistoryRow(
                    RebuildTaskStatuses.Label(t.Status),
                    t.OrderCount,
                    t.DeliveryCount,
                    string.IsNullOrWhiteSpace(t.CreatorName) ? "-" : t.CreatorName,
                    BeijingTime.FormatDateTime(t.CreatedAt),
                    BeijingTime.FormatDateTime(t.FinishedAt),
                    string.Equals(t.Status, RebuildTaskStatuses.Failed, StringComparison.Ordinal)
                        ? (string.IsNullOrWhiteSpace(t.ErrorMessage) ? t.Message : t.ErrorMessage)
                        : (string.IsNullOrWhiteSpace(t.Message) ? "-" : t.Message)))
                .ToList();
        }
        catch (Exception ex)
        {
            if (!_isClosed) MessageText.Text = $"刷新任务失败：{ApiErrorFormatter.Format(ex)}";
        }
        finally
        {
            if (!_isClosed) RefreshBtn.IsEnabled = true;
        }
    }

    private void RenderLatest(MaterialDeliveryRebuildTask? task)
    {
        if (task is null || string.IsNullOrWhiteSpace(task.Id))
        {
            StatusBadgeText.Text = "暂无任务";
            OrderCountText.Text = "0";
            DeliveryCountText.Text = "0";
            CreatedAtText.Text = "-";
            UpdatedAtText.Text = "-";
            MessageText.Text = "尚未发起过客户首次交付重建任务。";
            return;
        }

        StatusBadgeText.Text = RebuildTaskStatuses.Label(task.Status);
        OrderCountText.Text = task.OrderCount.ToString("N0");
        DeliveryCountText.Text = task.DeliveryCount.ToString("N0");
        CreatedAtText.Text = BeijingTime.FormatDateTime(task.CreatedAt);
        UpdatedAtText.Text = BeijingTime.FormatDateTime(task.UpdatedAt);

        var isFailed = string.Equals(task.Status, RebuildTaskStatuses.Failed, StringComparison.Ordinal);
        var isSuccess = string.Equals(task.Status, RebuildTaskStatuses.Success, StringComparison.Ordinal);
        var isActive = RebuildTaskStatuses.IsActive(task.Status);

        StatusBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
            isFailed ? "#FEF2F2" : isSuccess ? "#ECFDF5" : isActive ? "#FFFBEB" : "#F3F4F6"));
        StatusBadgeText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
            isFailed ? "#B91C1C" : isSuccess ? "#047857" : isActive ? "#B45309" : "#374151"));

        if (isFailed)
        {
            MessageBoxBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FEF2F2"));
            MessageBoxBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FECACA"));
            MessageText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#B91C1C"));
            MessageText.Text = string.IsNullOrWhiteSpace(task.ErrorMessage) ? task.Message : task.ErrorMessage;
        }
        else
        {
            MessageBoxBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F3F6F5"));
            MessageBoxBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E3ECE9"));
            MessageText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#374151"));
            MessageText.Text = string.IsNullOrWhiteSpace(task.Message) ? "任务正常执行中或已完成。" : task.Message;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
