using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Views;

public partial class MaterialPriceHistoryWindow : FluentWindow
{
    private sealed record PriceDisplayRow(
        string SinceText,
        string CustomerId,
        string CustomerName,
        decimal RawPrice,
        string PriceText,
        string SourceLabel,
        string ValidLabel,
        bool CanDeleteRow,
        string DeleteTooltip);

    private readonly IWmsApiClient _apiClient;
    private readonly MaterialItem _material;
    private readonly string? _customerId;
    private readonly bool _allowDelete;
    private bool _deleting;
    private bool _isClosed;

    public bool HasChanges { get; private set; }

    public MaterialPriceHistoryWindow(IWmsApiClient apiClient, MaterialItem material, string? customerId, bool allowDelete = false)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _material = material;
        _customerId = customerId;
        _allowDelete = allowDelete;
        ActionColumn.Visibility = allowDelete ? Visibility.Visible : Visibility.Collapsed;

        MaterialHeaderText.Text = $"{material.Name}（型号：{material.Model} ｜ 规格：{material.Specification} ｜ 单位：{material.Unit}）";
        Closed += (_, _) => _isClosed = true;
        Loaded += async (_, _) =>
        {
            try
            {
                await LoadAsync();
            }
            catch (Exception ex)
            {
                if (!_isClosed) StatusText.Text = $"查询失败：{ApiErrorFormatter.Format(ex)}";
            }
        };
    }

    private async Task LoadAsync()
    {
        try
        {
            var list = await _apiClient.GetMaterialPricesAsync(_material.Id, _customerId);
            var rows = list
                .OrderByDescending(x => x.Since)
                .Select(p =>
                {
                    var canDel = _allowDelete && !string.IsNullOrWhiteSpace(p.CustomerId);
                    var tip = canDel
                        ? "删除此条客户参考单价"
                        : "初始无关联客户的手动单价暂不支持直接删除";
                    return new PriceDisplayRow(
                        BeijingTime.FormatDateTime(p.Since),
                        p.CustomerId,
                        string.IsNullOrWhiteSpace(p.CustomerName) ? "-" : p.CustomerName,
                        p.Price,
                        p.Price.ToString("0.000"),
                        p.SourceType switch
                        {
                            "material_quote" => "报价单定价",
                            "outbound" => "出库成交价",
                            "manual" => "手工录入",
                            _ => p.SourceType
                        },
                        p.SourceValid ? "有效" : $"无效（{p.SourceInvalidReason}）",
                        canDel,
                        tip);
                })
                .ToList();
            PricesGrid.ItemsSource = rows;
            StatusText.Text = rows.Count == 0 ? "暂无该物料的历史价格记录。" : $"共找到 {rows.Count} 条历史价格记录（按时间倒序）。";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"查询失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    private async void OnDeletePriceClick(object sender, RoutedEventArgs e)
    {
        if (_deleting || _isClosed) return;
        if (sender is not System.Windows.Controls.Button { DataContext: PriceDisplayRow row } || !row.CanDeleteRow)
        {
            return;
        }
        var confirm = System.Windows.MessageBox.Show(
            this,
            $"确认删除「{_material.Model}」给「{row.CustomerName}」的参考单价 ¥ {row.PriceText} 吗？",
            "删除历史单价",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);
        if (confirm != System.Windows.MessageBoxResult.Yes) return;

        _deleting = true;
        try
        {
            await _apiClient.DeleteMaterialPriceAsync(_material.Id, row.CustomerId, row.RawPrice);
            HasChanges = true;
            if (!_isClosed)
            {
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            if (!_isClosed)
            {
                System.Windows.MessageBox.Show(
                    this,
                    ApiErrorFormatter.Format(ex),
                    "删除失败",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Error);
            }
        }
        finally
        {
            _deleting = false;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
