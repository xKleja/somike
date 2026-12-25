using System;
using System.Globalization;
using Microsoft.UI.Xaml.Data;

namespace Somike.Controls;

/// <summary>How volumes and levels are written, in labels and in the slider tooltip.</summary>
public sealed partial class LevelFormat : IValueConverter
{
    /// <summary>"%", "dB", "+dB" (with a plus sign: a change, not a level) or "s" (seconds, shown as 1:05).</summary>
    public string Unit { get; set; } = "%";

    public static string Percent(double value) => string.Create(CultureInfo.CurrentCulture, $"{Math.Round(value):0}%");
    public static string Decibel(double value) => string.Create(CultureInfo.CurrentCulture, $"{Math.Round(value):0;\u22120;0} dB");
    public static string Change(double value) => string.Create(CultureInfo.CurrentCulture, $"{Math.Round(value):+0;\u22120;0} dB");

    public static string Time(double seconds)
    {
        var time = TimeSpan.FromSeconds(double.IsFinite(seconds) ? Math.Clamp(seconds, 0, 359999) : 0);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var number = System.Convert.ToDouble(value, CultureInfo.InvariantCulture);
        return Unit switch { "dB" => Decibel(number), "+dB" => Change(number), "s" => Time(number), _ => Percent(number) };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
