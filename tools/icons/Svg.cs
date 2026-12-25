using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace Somike.Icons;

/// <summary>
/// The small part of SVG our sources use: g (id, transform, opacity), path, rect, circle, line, solid colours and
/// linearGradient in user space. Anything else throws, so a source cannot silently lose a shape.
/// </summary>
internal sealed class Svg
{
    private readonly XElement root;
    private readonly Dictionary<string, Brush> paints = [];

    public Svg(string file)
    {
        root = XDocument.Load(file).Root!;
        Size = Number(root, "viewBox", 3);
        foreach (var gradient in root.Descendants().Where(e => e.Name.LocalName == "linearGradient"))
        {
            var brush = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new(Number(gradient, "x1"), Number(gradient, "y1")),
                EndPoint = new(Number(gradient, "x2"), Number(gradient, "y2")),
            };
            foreach (var stop in gradient.Elements())
                brush.GradientStops.Add(new(Color(Text(stop, "stop-color")!, Number(stop, "stop-opacity", 0, 1)), Number(stop, "offset")));
            paints[$"url(#{Text(gradient, "id")})"] = brush;
        }
    }

    public double Size { get; }

    /// <summary>The whole picture, or only the top-level groups with these ids.</summary>
    public Drawing Draw(params string[] groups)
    {
        var result = new DrawingGroup();
        var inherited = new Style(Text(root, "fill") ?? "#000", Text(root, "stroke") ?? "none", Number(root, "stroke-width", 0, 1), Text(root, "stroke-linecap") ?? "butt");
        foreach (var e in root.Elements().Where(e => e.Name.LocalName is not ("defs" or "title")))
            if (groups.Length == 0 || groups.Contains(Text(e, "id"))) result.Children.Add(Draw(e, inherited));
        return result;
    }

    private sealed record Style(string Fill, string Stroke, double Width, string Cap);

    private Drawing Draw(XElement e, Style s)
    {
        s = new(Text(e, "fill") ?? s.Fill, Text(e, "stroke") ?? s.Stroke, Number(e, "stroke-width", 0, s.Width), Text(e, "stroke-linecap") ?? s.Cap);
        var group = new DrawingGroup { Opacity = Number(e, "opacity", 0, 1) };
        if (Text(e, "transform") is { } t)
        {
            var parts = t.Split('(', ')', ',', ' ');
            group.Transform = parts[0] == "translate" ? new TranslateTransform(Parse(parts[1]), Parse(parts[2])) : throw new NotSupportedException(t);
        }
        if (e.Name.LocalName == "g")
        {
            foreach (var child in e.Elements()) group.Children.Add(Draw(child, s));
            return group;
        }
        double N(string name) => Number(e, name);
        Geometry shape = e.Name.LocalName switch
        {
            "path" => Geometry.Parse(Text(e, "d")),
            "rect" => new RectangleGeometry(new Rect(N("x"), N("y"), N("width"), N("height")), N("rx"), N("rx")),
            "circle" => new EllipseGeometry(new Point(N("cx"), N("cy")), N("r"), N("r")),
            "line" => new LineGeometry(new(N("x1"), N("y1")), new(N("x2"), N("y2"))),
            _ => throw new NotSupportedException(e.Name.LocalName),
        };
        var cap = s.Cap == "round" ? PenLineCap.Round : PenLineCap.Flat;
        var pen = s.Stroke == "none" ? null : new Pen(Paint(s.Stroke), s.Width) { StartLineCap = cap, EndLineCap = cap, LineJoin = PenLineJoin.Round };
        group.Children.Add(new GeometryDrawing(s.Fill == "none" ? null : Paint(s.Fill), pen, shape));
        return group;
    }

    private Brush Paint(string value) => paints.TryGetValue(value, out var brush) ? brush : new SolidColorBrush(Color(value, 1));

    private static Color Color(string hex, double opacity)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        c.A = (byte)Math.Round(opacity * 255);
        return c;
    }

    private static string? Text(XElement e, string name) => (string?)e.Attribute(name);
    private static double Parse(string text) => double.Parse(text, CultureInfo.InvariantCulture);
    private static double Number(XElement e, string name, int index = 0, double fallback = 0) =>
        Text(e, name) is { } text ? Parse(text.Split(' ')[index]) : fallback;
}
