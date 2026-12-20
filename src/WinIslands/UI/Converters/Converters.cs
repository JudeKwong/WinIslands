using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

namespace WinIslands.UI.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var b = value is true;
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility.Visible;
}

/// <summary>字符串为空 → Collapsed；非空 → Visible（用于错误提示等可选文本）。</summary>
public sealed class EmptyStringToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        var empty = string.IsNullOrEmpty(value as string);
        var visible = Invert ? empty : !empty;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; } // true = visible when null

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        // Invert=false：有值（非 null）时可见；Invert=true：为 null 时可见
        var visible = value is not null;
        if (Invert) visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class TimeSpanToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is TimeSpan ts && ts >= TimeSpan.Zero)
            return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
        if (value is double seconds) return TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"m\:ss");
        return "0:00";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Converts an opacity double (0..1) to a Visibility (used for fade-out in compact mode).</summary>


/// <summary>
/// Converts an icon string to the proper font family:
/// Segoe MDL2 Assets for private-use-area glyphs (U+E000-U+F8FF), otherwise Segoe UI Emoji.
/// Used by component icons so users can enter either MDL2 glyphs or emoji.
/// </summary>
public sealed class Mdl2GlyphFontConverter : IValueConverter
{
    private static readonly System.Windows.Media.FontFamily Mdl2 = new("Segoe MDL2 Assets");
    private static readonly System.Windows.Media.FontFamily Emoji = new("Segoe UI Emoji");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        try
        {
            var s = value?.ToString();
            if (!string.IsNullOrEmpty(s))
            {
                var cp = char.ConvertToUtf32(s, 0);
                if (cp >= 0xE000 && cp <= 0xF8FF) return Mdl2;
            }
        }
        catch { /* fall through */ }
        return Emoji;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class OpacityToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is double d && d > 0.01 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// 把字符串型选项绑定到单选的 RadioButton：Convert 判断当前值是否等于 ConverterParameter，
/// ConvertBack 只在被选中的那一刻写回参数值（取消选中不写入）。
/// 用于「液态玻璃：关闭 / 通透 / 磨砂 / 自定义」这类三选以上的单选组。
/// </summary>
public sealed class OptionEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => string.Equals(value as string, parameter as string, StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true && parameter is string option ? option : Binding.DoNothing;
}
