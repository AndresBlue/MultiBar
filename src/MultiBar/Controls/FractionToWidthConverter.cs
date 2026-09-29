using System.Globalization;
using System.Windows.Data;

namespace MultiBar.Controls;

/// <summary>
/// Converts a 0..1 fraction into a width, given the full width as the converter parameter.
/// </summary>
public sealed class FractionToWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double fraction = value is double d ? d : 0;
        double full = double.TryParse(parameter?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double p) ? p : 0;
        return Math.Clamp(fraction, 0, 1) * full;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
