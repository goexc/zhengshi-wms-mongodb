using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZhengshiWMS.Core.Api;
using ZhengshiWMS.Infrastructure.Printing;

namespace ZhengshiWMS.App.Modules.Common;

public sealed record VoucherBadgeVm(string Text, Brush Background, Brush Border, Brush Foreground);

public sealed record VoucherAnnexThumbVm(
    string Key,
    int Index,
    string? ThumbUrl,
    bool IsImageFile,
    string FileBadge,
    IReadOnlyList<string> AllAnnexes,
    string DocumentCode);

/// <summary>
/// 纸单视觉辅助器：提供冻结语义色板、二维码位图 LRU 缓存、竖排联次文本与附件缩略图构建。
/// </summary>
public static class VoucherVisualHelper
{
    private const int MaxQrCacheEntries = 256;
    private static readonly object QrLock = new();
    private static readonly Dictionary<string, BitmapSource> QrCache = new(StringComparer.Ordinal);
    private static readonly Queue<string> QrOrder = new();

    // 冻结画刷（零 GC 分配，跨线程安全）
    public static readonly Brush BlueChipBg = Frozen(Color.FromArgb(20, 27, 86, 168));
    public static readonly Brush BlueChipBorder = Frozen(Color.FromArgb(107, 27, 86, 168));
    public static readonly Brush BlueDeepFg = Frozen(Color.FromRgb(20, 64, 128));

    public static readonly Brush GreenChipBg = Frozen(Color.FromArgb(20, 30, 126, 69));
    public static readonly Brush GreenChipBorder = Frozen(Color.FromArgb(107, 30, 126, 69));
    public static readonly Brush GreenFg = Frozen(Color.FromRgb(30, 126, 69));

    public static readonly Brush AmberChipBg = Frozen(Color.FromArgb(26, 180, 83, 9));
    public static readonly Brush AmberChipBorder = Frozen(Color.FromArgb(102, 180, 83, 9));
    public static readonly Brush AmberFg = Frozen(Color.FromRgb(180, 83, 9));

    public static readonly Brush RedChipBg = Frozen(Color.FromArgb(20, 198, 40, 40));
    public static readonly Brush RedChipBorder = Frozen(Color.FromArgb(107, 198, 40, 40));
    public static readonly Brush RedFg = Frozen(Color.FromRgb(198, 40, 40));

    public static readonly Brush MutedChipBg = Frozen(Color.FromArgb(15, 17, 24, 39));
    public static readonly Brush MutedChipBorder = Frozen(Color.FromArgb(62, 17, 24, 39));
    public static readonly Brush MutedFg = Frozen(Color.FromRgb(63, 75, 92));

    public static readonly Brush DangerSolidBg = Frozen(Color.FromRgb(220, 38, 38));
    public static readonly Brush WarningSolidBg = Frozen(Color.FromRgb(217, 119, 6));
    public static readonly Brush DangerPlainBg = Frozen(Color.FromRgb(254, 242, 242));
    public static readonly Brush DangerPlainBorder = Frozen(Color.FromRgb(252, 165, 165));
    public static readonly Brush WarningPlainBg = Frozen(Color.FromRgb(255, 251, 235));
    public static readonly Brush WarningPlainBorder = Frozen(Color.FromRgb(252, 211, 77));
    public static readonly Brush InfoPlainBg = Frozen(Color.FromRgb(243, 244, 246));
    public static readonly Brush InfoPlainBorder = Frozen(Color.FromRgb(209, 213, 219));
    public static readonly Brush WhiteFg = Frozen(Colors.White);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static VoucherBadgeVm DangerSolidTag(string text) => new(text, DangerSolidBg, DangerSolidBg, WhiteFg);
    public static VoucherBadgeVm WarningSolidTag(string text) => new(text, WarningSolidBg, WarningSolidBg, WhiteFg);
    public static VoucherBadgeVm DangerPlainTag(string text) => new(text, DangerPlainBg, DangerPlainBorder, RedFg);
    public static VoucherBadgeVm WarningPlainTag(string text) => new(text, WarningPlainBg, WarningPlainBorder, AmberFg);
    public static VoucherBadgeVm InfoPlainTag(string text) => new(text, InfoPlainBg, InfoPlainBorder, MutedFg);

    public static VoucherBadgeVm PaperChip(string text, string tone) => tone switch
    {
        "green" => new(text, GreenChipBg, GreenChipBorder, GreenFg),
        "amber" => new(text, AmberChipBg, AmberChipBorder, AmberFg),
        "red" => new(text, RedChipBg, RedChipBorder, RedFg),
        "muted" => new(text, MutedChipBg, MutedChipBorder, MutedFg),
        _ => new(text, BlueChipBg, BlueChipBorder, BlueDeepFg)
    };

    public static Brush StampBrush(string tone) => tone switch
    {
        "verified" => GreenFg,
        "review" or "rejected" => RedFg,
        _ => AmberFg
    };

    public static BitmapSource? GetOrCreateQrBitmap(string? code)
    {
        var clean = code?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(clean))
        {
            return null;
        }

        lock (QrLock)
        {
            if (QrCache.TryGetValue(clean, out var existing))
            {
                return existing;
            }
        }

        var png = QrCodeHelper.EncodeOrderQrPng(clean, pixelsPerModule: 4);
        var bmp = QrCodeHelper.DecodeBitmapSource(png);
        if (bmp is null)
        {
            return null;
        }

        lock (QrLock)
        {
            if (!QrCache.ContainsKey(clean))
            {
                if (QrCache.Count >= MaxQrCacheEntries && QrOrder.Count > 0)
                {
                    var oldest = QrOrder.Dequeue();
                    QrCache.Remove(oldest);
                }
                QrCache[clean] = bmp;
                QrOrder.Enqueue(clean);
            }
            return QrCache[clean];
        }
    }

    public static IReadOnlyList<VoucherAnnexThumbVm> BuildAnnexThumbs(
        IWmsApiClient? apiClient,
        IReadOnlyList<string>? annex,
        string documentCode)
    {
        if (annex is not { Count: > 0 })
        {
            return [];
        }

        var list = new List<VoucherAnnexThumbVm>(annex.Count);
        for (var i = 0; i < annex.Count; i++)
        {
            var key = annex[i] ?? string.Empty;
            var ext = Path.GetExtension(key).ToLowerInvariant();
            var isImage = ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".bmp";
            string? thumbUrl = null;
            if (isImage && apiClient is not null && !string.IsNullOrWhiteSpace(key))
            {
                thumbUrl = apiClient.BuildImageUrl(key, "_296x148");
            }
            var badge = string.IsNullOrEmpty(ext) ? "附件" : ext.TrimStart('.').ToUpperInvariant();
            list.Add(new VoucherAnnexThumbVm(key, i, thumbUrl, isImage, badge, annex, documentCode));
        }
        return list;
    }

    /// <summary>
    /// 竖排纸单边注文本（将横排联次边注转为直立单列字符，对齐 CSS writing-mode: vertical-rl; text-orientation: upright）。
    /// </summary>
    public static string ToVerticalStub(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var chars = text.Where(c => !char.IsWhiteSpace(c)).Select(c => c.ToString());
        return string.Join("\n", chars);
    }
}
