using System;
using System.Globalization;
using System.Windows.Data;

namespace NOWT.Converters;

// A share of a size: the size times the parameter (e.g. 0.27). Before the size is known (0),
// no limit.
[ValueConversion(typeof(double), typeof(double))]
public class FractionConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var size = value is double d ? d : 0;
        var share = double.TryParse(parameter as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : 1;
        return size > 0 ? size * share : double.PositiveInfinity;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
