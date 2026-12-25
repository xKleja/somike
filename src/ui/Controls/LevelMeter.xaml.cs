using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Somike.Controls;

/// <summary>A level bar with an optional marked good range. Not read out: it changes 20 times per second.</summary>
public sealed partial class LevelMeter : UserControl
{
    private double goodFrom = double.NaN, goodTo = double.NaN;

    public LevelMeter() => InitializeComponent();

    public double Minimum { get => Bar.Minimum; set { Bar.Minimum = value; Bar.Value = Math.Max(Bar.Value, value); UpdateRange(); } }
    public double Maximum { get => Bar.Maximum; set { Bar.Maximum = value; UpdateRange(); } }
    public double GoodFrom { get => goodFrom; set { goodFrom = value; UpdateRange(); } }
    public double GoodTo { get => goodTo; set { goodTo = value; UpdateRange(); } }
    public double Value { get => Bar.Value; set => Bar.Value = Math.Clamp(value, Bar.Minimum, Bar.Maximum); }

    public void Clear() => Bar.Value = Bar.Minimum;

    private void UpdateRange()
    {
        if (!(Minimum <= goodFrom && goodFrom < goodTo && goodTo <= Maximum)) return;
        Before.Width = new GridLength(goodFrom - Minimum, GridUnitType.Star);
        Good.Width = new GridLength(goodTo - goodFrom, GridUnitType.Star);
        After.Width = new GridLength(Maximum - goodTo, GridUnitType.Star);
        Range.Visibility = Visibility.Visible;
    }
}
