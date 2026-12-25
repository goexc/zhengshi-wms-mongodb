using System.Globalization;
using System.Text;

namespace ZhengshiWMS.Core.Services;

/// <summary>
/// 统一高精度财务金额换算、税额试算与人民币大写格式化（全程基于 decimal 与整数分 long）。
/// </summary>
public static class MoneyPrecision
{
    private static readonly char[] Digits = ['零', '壹', '贰', '叁', '肆', '伍', '陆', '柒', '捌', '玖'];
    private static readonly string[] SmallUnits = ["", "拾", "佰", "仟"];
    private static readonly string[] BigUnits = ["", "万", "亿", "兆"];

    public static decimal RoundMoney(decimal value)
        => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// 严格数值解析：仅接受十进制数字与小数点（可选负号），严禁吞掉千分位逗号（防止将 100,50 误读为 10050）或尾部符号/科学计数法。
    /// </summary>
    public static bool TryParseStrictDecimal(string? text, out decimal value, bool allowNegative = false)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        var trimmed = text.Trim();
        var styles = allowNegative
            ? NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign
            : NumberStyles.AllowDecimalPoint;
        if (!decimal.TryParse(trimmed, styles, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }
        if (!allowNegative && parsed < 0m)
        {
            return false;
        }
        value = parsed;
        return true;
    }

    public static long ToCents(decimal yuan)
        => (long)Math.Round(yuan * 100m, 0, MidpointRounding.AwayFromZero);

    public static decimal FromCents(long cents)
        => cents / 100m;

    public static decimal ComputeTaxAmount(decimal amountExcludingTax, decimal taxRatePercent)
        => RoundMoney(amountExcludingTax * taxRatePercent / 100m);

    public static string FormatYuan(decimal value)
        => $"¥{RoundMoney(value):N2}";

    /// <summary>
    /// 人民币金额转大写中文（如 1234.50 -> 壹仟贰佰叁拾肆元伍角整，0 -> 零元整）。
    /// </summary>
    public static string ToChineseUpper(decimal amount)
    {
        var rounded = RoundMoney(amount);
        var negative = rounded < 0m;
        var abs = Math.Abs(rounded);
        var totalCents = ToCents(abs);
        if (totalCents == 0)
        {
            return "零元整";
        }

        var integerPart = totalCents / 100;
        var jiao = (int)((totalCents % 100) / 10);
        var fen = (int)(totalCents % 10);

        var sb = new StringBuilder();
        if (negative)
        {
            sb.Append('负');
        }

        if (integerPart > 0)
        {
            sb.Append(ConvertIntegerPart(integerPart));
            sb.Append('元');
        }

        if (jiao == 0 && fen == 0)
        {
            sb.Append('整');
        }
        else if (jiao == 0)
        {
            if (integerPart > 0) sb.Append('零');
            sb.Append(Digits[fen]).Append('分');
        }
        else if (fen == 0)
        {
            sb.Append(Digits[jiao]).Append("角整");
        }
        else
        {
            sb.Append(Digits[jiao]).Append('角').Append(Digits[fen]).Append('分');
        }

        return sb.ToString();
    }

    private static string ConvertIntegerPart(long integerPart)
    {
        var sections = new List<int>();
        var remaining = integerPart;
        while (remaining > 0)
        {
            sections.Add((int)(remaining % 10000));
            remaining /= 10000;
        }

        var sb = new StringBuilder();
        var needZeroBetweenSections = false;

        for (var i = sections.Count - 1; i >= 0; i--)
        {
            var sec = sections[i];
            if (sec == 0)
            {
                if (sb.Length > 0)
                {
                    needZeroBetweenSections = true;
                }
                continue;
            }

            if (needZeroBetweenSections || (sb.Length > 0 && sec < 1000))
            {
                if (sb.Length > 0 && sb[^1] != '零')
                {
                    sb.Append('零');
                }
            }

            sb.Append(ConvertSection(sec));
            if (i < BigUnits.Length)
            {
                sb.Append(BigUnits[i]);
            }
            needZeroBetweenSections = false;
        }

        return sb.ToString();
    }

    private static string ConvertSection(int section)
    {
        var sb = new StringBuilder();
        var zeroFlag = false;
        for (var pos = 3; pos >= 0; pos--)
        {
            var divisor = (int)Math.Pow(10, pos);
            var d = (section / divisor) % 10;
            if (d == 0)
            {
                if (sb.Length > 0)
                {
                    zeroFlag = true;
                }
            }
            else
            {
                if (zeroFlag)
                {
                    sb.Append('零');
                    zeroFlag = false;
                }
                sb.Append(Digits[d]);
                sb.Append(SmallUnits[pos]);
            }
        }
        return sb.ToString();
    }
}
