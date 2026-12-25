using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Somike.Engine;

namespace Somike.Controls;

/// <summary>The icon of an app from the engine, or a neutral symbol until (or if never) one arrives.</summary>
public sealed partial class AppIcon : UserControl
{
    private const string UnknownApp = "\uECAA", Speakers = "\uE7F5";
    private static readonly Dictionary<string, (string Data, BitmapImage Image)> Cache = new(StringComparer.OrdinalIgnoreCase);
    private AudioApp? app;

    public AppIcon()
    {
        InitializeComponent();
        Loaded += (_, _) => { App.Current.Engine.IconsChanged += Refresh; Refresh(); };
        Unloaded += (_, _) => App.Current.Engine.IconsChanged -= Refresh;
    }

    public AudioApp? Source
    {
        get => app;
        set { if (app == value) return; app = value; Refresh(); }
    }

    private void Refresh()
    {
        var image = app is { System: false } ? Find(app.IconKey) : null;
        if (!ReferenceEquals(Picture.Source, image)) Picture.Source = image;
        Glyph.Glyph = app is { System: true } ? Speakers : UnknownApp;
        Placeholder.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The picture for an <see cref="AudioApp.IconKey"/>, or null while the engine has none.</summary>
    internal static BitmapImage? Find(string key)
    {
        if (key.Length == 0 || !App.Current.Engine.Icons.TryGetValue(key, out var data)) return null;
        if (Cache.TryGetValue(key, out var known) && known.Data == data) return known.Image;
        var comma = data.IndexOf(',');
        var bytes = new byte[data.Length];
        if (comma < 0 || !Convert.TryFromBase64Chars(data.AsSpan(comma + 1), bytes, out var length)) return null;
        var image = new BitmapImage();
        _ = image.SetSourceAsync(new MemoryStream(bytes, 0, length).AsRandomAccessStream());
        Cache[key] = (data, image);
        return image;
    }
}
