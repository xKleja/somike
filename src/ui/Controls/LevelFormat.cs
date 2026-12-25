using System;
using System.Globalization;
using Microsoft.UI.Xaml.Data;

namespace Somike.Controls;

/// <summary>How volumes and levels are written, in labels and in the slider tooltip.</summary>
public sealed partial class LevelFormat : IValueConverter
{
    /// <summary>"%", "dB" or "+dB" (with a plus sign: a change, not a level).</summary>
    public string Unit { get; set; } = "%";

    public static string Percent(double value) => string.Create(CultureInfo.CurrentCulture, $"{Math.Round(value):0}%");
    public static string Decibel(double value) => string.Create(CultureInfo.CurrentCulture, $"{Math.Round(value):0;\u22120;0} dB");
    public static string Change(double value) => string.Create(CultureInfo.CurrentCulture, $"{Math.Round(value):+0;\u22120;0} dB");

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var number = System.Convert.ToDouble(value, CultureInfo.InvariantCulture);
        return Unit switch { "dB" => Decibel(number), "+dB" => Change(number), _ => Percent(number) };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
