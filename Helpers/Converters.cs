using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace DarkClean.Helpers;

public sealed class StringNotEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string text && !string.IsNullOrWhiteSpace(text) ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Turns a 0-100 percentage into a StrokeDashArray for a ring drawn with a fixed
/// stroke thickness, so the ellipse stroke shows only the filled share.
/// </summary>
public sealed class PercentToDashArrayConverter : IValueConverter
{
    private const double Diameter = 96d;
    private const double Thickness = 8d;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var percent = value is double d ? d : 0d;
        if (double.IsNaN(percent) || percent < 0d) percent = 0d;
        if (percent > 100d) percent = 100d;
        var circumference = Math.PI * (Diameter - Thickness);
        var units = circumference / Thickness;
        var filled = units * (percent / 100d);
        return new DoubleCollection { filled, units };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
