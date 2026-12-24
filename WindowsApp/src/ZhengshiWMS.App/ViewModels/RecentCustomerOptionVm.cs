using CommunityToolkit.Mvvm.ComponentModel;
using ZhengshiWMS.Core.Contracts;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.ViewModels;

public sealed partial class RecentCustomerOptionVm : ObservableObject
{
    public OutboundRecentCustomerItem Item { get; }
    public int Rank { get; }

    [ObservableProperty] private bool _isSelected;

    public string CustomerId => Item.CustomerId;
    public string CustomerName => Item.CustomerName;
    public long OrderCount => Item.OrderCount;
    public bool IsTopRank => Rank <= 3;
    public string RankText => Rank.ToString();
    public string BadgeText => IsSelected ? "✓ 已选" : $"{OrderCount} 单";

    public string SubLine
    {
        get
        {
            var parts = new List<string>(3);
            if (IsSelected)
            {
                parts.Add($"近5天 {OrderCount} 单");
            }
            var timeLabel = FormatRecentTime(Item.LastCreatedAt);
            if (!string.IsNullOrEmpty(timeLabel))
            {
                parts.Add($"最近 {timeLabel}");
            }
            var entity = !string.IsNullOrWhiteSpace(Item.OperatingEntityShortName)
                ? Item.OperatingEntityShortName.Trim()
                : Item.OperatingEntityName.Trim();
            if (!string.IsNullOrEmpty(entity))
            {
                parts.Add(entity);
            }
            return string.Join(" · ", parts);
        }
    }

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(SubLine));
    }

    public RecentCustomerOptionVm(OutboundRecentCustomerItem item, int rank, bool isSelected)
    {
        Item = item;
        Rank = rank;
        _isSelected = isSelected;
    }

    private static string FormatRecentTime(long unixSeconds)
    {
        if (unixSeconds <= 0) return string.Empty;
        var dt = BeijingTime.FromUnix(unixSeconds);
        var today = BeijingTime.Today;
        if (dt.Date == today) return $"今天 {dt:HH:mm}";
        if (dt.Date == today.AddDays(-1)) return $"昨天 {dt:HH:mm}";
        return dt.ToString("MM-dd HH:mm");
    }
}
