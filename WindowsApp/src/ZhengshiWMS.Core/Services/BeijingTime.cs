using System.Globalization;

namespace ZhengshiWMS.Core.Services;

public static class BeijingTime
{
    public static readonly TimeZoneInfo Zone = ResolveChinaZone();

    private static TimeZoneInfo ResolveChinaZone()
    {
        foreach (var id in new[] { "China Standard Time", "Asia/Shanghai" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }
        return TimeZoneInfo.CreateCustomTimeZone("CST", TimeSpan.FromHours(8), "China Standard Time", "China Standard Time");
    }

    public static DateTimeOffset Now => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone);

    public static DateTime Today => Now.Date;

    public static long StartOfDayUnix(DateTime date)
    {
        var localMidnight = new DateTimeOffset(date.Year, date.Month, date.Day, 0, 0, 0, TimeSpan.FromHours(8));
        return localMidnight.ToUnixTimeSeconds();
    }

    public static long EndOfDayUnix(DateTime date)
    {
        var localEnd = new DateTimeOffset(date.Year, date.Month, date.Day, 23, 59, 59, TimeSpan.FromHours(8));
        return localEnd.ToUnixTimeSeconds();
    }

    public static long LocalDateTimeToUnix(DateTime dt)
    {
        var offset = new DateTimeOffset(dt.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, dt.Second, TimeSpan.FromHours(8));
        return offset.ToUnixTimeSeconds();
    }

    public static DateTime FromUnix(long unixSeconds)
    {
        return TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(unixSeconds), Zone).DateTime;
    }

    public static string FormatDate(long unixSeconds)
        => unixSeconds <= 0 ? "-" : FromUnix(unixSeconds).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string FormatDate(DateTime date)
        => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static bool TryParseDate(string? value, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        return DateOnly.TryParseExact(
            value.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    public static string FormatDateTime(long unixSeconds)
        => unixSeconds <= 0 ? "-" : FromUnix(unixSeconds).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static string CurrentMonthPrefix()
        => Now.ToString("yyyyMM", CultureInfo.InvariantCulture);
}
