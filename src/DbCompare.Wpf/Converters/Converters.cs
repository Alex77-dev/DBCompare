using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using DbCompare.Domain.Comparison;
using DbCompare.Wpf.ViewModels;

namespace DbCompare.Wpf.Converters;

/// <summary>Status colours. Missing in Target (will be created) is green, Extra in Target (would be dropped) is red.</summary>
public static class StatusBrushes
{
    public static readonly SolidColorBrush Equal = Freeze(Color.FromRgb(0x8A, 0x8F, 0x98));
    public static readonly SolidColorBrush SourceOnly = Freeze(Color.FromRgb(0x2E, 0x7D, 0x32));
    public static readonly SolidColorBrush TargetOnly = Freeze(Color.FromRgb(0xC6, 0x28, 0x28));
    public static readonly SolidColorBrush Modified = Freeze(Color.FromRgb(0xE0, 0x7B, 0x00));
    public static readonly SolidColorBrush Error = Freeze(Color.FromRgb(0x6A, 0x1B, 0x9A));

    public static Brush For(DifferenceStatus status) => status switch
    {
        DifferenceStatus.Equal => Equal,
        DifferenceStatus.SourceOnly => SourceOnly,
        DifferenceStatus.TargetOnly => TargetOnly,
        DifferenceStatus.Modified => Modified,
        _ => Error,
    };

    public static string Glyph(DifferenceStatus status) => status switch
    {
        DifferenceStatus.Equal => "=",
        DifferenceStatus.SourceOnly => "+",
        DifferenceStatus.TargetOnly => "−",
        DifferenceStatus.Modified => "≠",
        _ => "!",
    };

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

public sealed class StatusToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DifferenceStatus s ? StatusBrushes.For(s) : Brushes.Transparent;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StatusToGlyphConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DifferenceStatus s ? StatusBrushes.Glyph(s) : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StatusToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DifferenceStatus s ? Labels.Status(s) : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class ImpactToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is ChangeImpact i ? Labels.Impact(i) : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible when the value is not null (and not an empty string); pass "Invert" to flip.</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var hasValue = value is string s ? s.Length > 0 : value is not null;
        if (parameter as string == "Invert") hasValue = !hasValue;
        return hasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible for true; pass "Invert" to show for false.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (parameter as string == "Invert") flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Colours the connection test result: green for success, red for failure, grey while untested.</summary>
public sealed class TestResultToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        true => StatusBrushes.SourceOnly,
        false => StatusBrushes.TargetOnly,
        _ => StatusBrushes.Equal,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
