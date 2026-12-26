using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Somike.Controls;

/// <summary>
/// A level in segments, so that it does not look like something to drag. The good range is marked on the segments
/// themselves. Not read out: it changes 20 times per second.
/// </summary>
public sealed partial class LevelMeter : UserControl
{
    private const double UnlitGood = 0.4;
    private Border[] rest = [], lit = [];
    private int count;
    private double minimum, maximum = 1, value, goodFrom = double.NaN, goodTo = double.NaN;
    private int shown;

    public LevelMeter()
    {
        InitializeComponent();
        Segments = 40;
    }

    /// <summary>Fewer for a short meter, so that the segments keep their shape.</summary>
    public int Segments
    {
        get => count;
        set
        {
            if (value == count || value < 1) return;
            count = value;
            shown = 0;
            Track.Children.Clear();
            Track.ColumnDefinitions.Clear();
            (rest, lit) = (new Border[count], new Border[count]);
            for (var i = 0; i < count; i++)
            {
                Track.ColumnDefinitions.Add(new());
                Track.Children.Add(rest[i] = Segment("Segment", i, 1));
                Track.Children.Add(lit[i] = Segment("LitSegment", i, 0));
            }
            MarkRange();
            Show();
        }
    }

    public double Minimum { get => minimum; set { minimum = value; MarkRange(); Show(); } }
    public double Maximum { get => maximum; set { maximum = value; MarkRange(); Show(); } }
    public double GoodFrom { get => goodFrom; set { goodFrom = value; MarkRange(); } }
    public double GoodTo { get => goodTo; set { goodTo = value; MarkRange(); } }
    public double Value { get => value; set { this.value = value; Show(); } }

    public void Clear() => Value = double.NegativeInfinity;

    private void Show()
    {
        var part = (value - minimum) / (maximum - minimum);
        var next = part > 0 ? (int)Math.Round(Math.Min(part, 1) * count) : 0;
        // Only the segments between the old and the new level change.
        for (; shown < next; shown++) lit[shown].Opacity = 1;
        for (; shown > next; shown--) lit[shown - 1].Opacity = 0;
    }

    private void MarkRange()
    {
        if (!(minimum <= goodFrom && goodFrom < goodTo && goodTo <= maximum)) return;
        var step = (maximum - minimum) / count;
        for (var i = 0; i < count; i++)
        {
            var middle = minimum + (i + 0.5) * step;
            var good = middle > goodFrom && middle < goodTo;
            rest[i].Style = Look(good ? "GoodSegment" : "Segment");
            rest[i].Opacity = good ? UnlitGood : 1;
            lit[i].Style = Look(good ? "GoodSegment" : "LitSegment");
        }
    }

    private Border Segment(string style, int column, double opacity)
    {
        var segment = new Border { Style = Look(style), Opacity = opacity };
        Grid.SetColumn(segment, column);
        return segment;
    }

    private Style Look(string key) => (Style)Resources[key];
}
