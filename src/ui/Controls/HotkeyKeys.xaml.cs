using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Somike.Controls;

/// <summary>A hotkey drawn as its keys: [Ctrl] [Alt] [M]. Empty for none.</summary>
public sealed partial class HotkeyKeys : UserControl
{
    public static readonly DependencyProperty KeysProperty = DependencyProperty.Register(
        nameof(Keys), typeof(IReadOnlyList<string>), typeof(HotkeyKeys), new PropertyMetadata(null, (d, _) => ((HotkeyKeys)d).Render()));

    public HotkeyKeys() => InitializeComponent();

    public IReadOnlyList<string>? Keys { get => (IReadOnlyList<string>?)GetValue(KeysProperty); set => SetValue(KeysProperty, value); }

    /// <summary>One text line high, for use inside a line of text.</summary>
    public bool IsSmall { get; set; }

    private void Render()
    {
        var keys = Keys ?? [];
        Visibility = keys.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Lists reuse their tiles: most of the time only the same keys come again.
        if (Panel.Children.Cast<ContentControl>().Select(c => (string)c.Content).SequenceEqual(keys)) return;
        Panel.Spacing = IsSmall ? 2 : 4;
        Panel.Children.Clear();
        foreach (var key in keys)
            Panel.Children.Add(new ContentControl { Content = key, ContentTemplate = (DataTemplate)Resources[IsSmall ? "SmallKey" : "Key"], IsTabStop = false });
    }
}
