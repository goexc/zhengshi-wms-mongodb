using System.Windows;
using Wpf.Ui.Controls;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Views;

public partial class MaterialPriceHistoryWindow : FluentWindow
{
    private sealed record PriceDisplayRow(string SinceText, string CustomerName, string PriceText, string SourceLabel, string ValidLabel);

    private readonly IWmsApiClient _apiClient;
    private readonly MaterialItem _material;
    private readonly string? _customerId;

    public MaterialPriceHistoryWindow(IWmsApiClient apiClient, MaterialItem material, string? customerId)
    {
        InitializeComponent();
        _apiClient = apiClient;
        _material = material;
        _customerId = customerId;

        MaterialHeaderText.Text = $"{material.Name}（型号：{material.Model} ｜ 规格：{material.Specification} ｜ 单位：{material.Unit}）";
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var list = await _apiClient.GetMaterialPricesAsync(_material.Id, _customerId);
            var rows = list
                .OrderByDescending(x => x.Since)
                .Select(p => new PriceDisplayRow(
                    BeijingTime.FormatDateTime(p.Since),
                    string.IsNullOrWhiteSpace(p.CustomerName) ? "-" : p.CustomerName,
                    p.Price.ToString("0.000"),
                    p.SourceType switch
                    {
                        "material_quote" => "报价单定价",
                        "outbound" => "出库成交价",
                        "manual" => "手工录入",
                        _ => p.SourceType
                    },
                    p.SourceValid ? "有效" : $"无效（{p.SourceInvalidReason}）"))
                .ToList();
            PricesGrid.ItemsSource = rows;
            StatusText.Text = rows.Count == 0 ? "当前客户暂无该物料的历史价格记录。" : $"共找到 {rows.Count} 条历史价格记录（按时间倒序）。";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"查询失败：{ApiErrorFormatter.Format(ex)}";
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
