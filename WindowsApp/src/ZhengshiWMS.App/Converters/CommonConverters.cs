using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ZhengshiWMS.Core.Configuration;
using ZhengshiWMS.Core.Services;

namespace ZhengshiWMS.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility.Visible;
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is not Visibility.Visible;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is not true;
}

public sealed class BoolToGridLengthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not true)
        {
            return new GridLength(0);
        }

        if (parameter is string text && !string.IsNullOrWhiteSpace(text))
        {
            var trimmed = text.Trim();
            if (trimmed.EndsWith('*'))
            {
                var factorText = trimmed[..^1];
                var factor = string.IsNullOrEmpty(factorText)
                    ? 1d
                    : double.TryParse(factorText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedStar)
                        ? parsedStar
                        : 1d;
                return new GridLength(factor, GridUnitType.Star);
            }
            if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var px))
            {
                return new GridLength(px, GridUnitType.Pixel);
            }
        }

        return GridLength.Auto;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class StringNotEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => !string.IsNullOrWhiteSpace(value as string) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class ZeroToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int i && i == 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class NonZeroToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int i && i > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class StepIndexToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int current && parameter is string p && int.TryParse(p, out var target))
        {
            return current == target ? Visibility.Visible : Visibility.Collapsed;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class UnixDateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is long ts ? BeijingTime.FormatDate(ts) : "-";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class UnixDateTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is long ts ? BeijingTime.FormatDateTime(ts) : "-";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class StatusToBgBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush SignedBg = CreateFrozen(236, 253, 245);
    private static readonly SolidColorBrush DispatchedBg = CreateFrozen(255, 251, 235);
    private static readonly SolidColorBrush DefaultBg = CreateFrozen(243, 244, 246);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value as string) switch
    {
        OutboundStatuses.Signed => SignedBg,
        OutboundStatuses.Dispatched => DispatchedBg,
        _ => DefaultBg
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }
}

public sealed class StatusToFgBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush SignedFg = CreateFrozen(4, 120, 87);
    private static readonly SolidColorBrush DispatchedFg = CreateFrozen(180, 83, 9);
    private static readonly SolidColorBrush DefaultFg = CreateFrozen(75, 85, 99);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value as string) switch
    {
        OutboundStatuses.Signed => SignedFg,
        OutboundStatuses.Dispatched => DispatchedFg,
        _ => DefaultFg
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }
}
