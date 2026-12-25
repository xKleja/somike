using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Somike.Controls;

/// <summary>Placeholder until the real card is merged: takes its space in the "media" demo scenarios, otherwise collapsed.</summary>
public sealed partial class NowPlayingCard : UserControl
{
    public NowPlayingCard()
    {
        InitializeComponent();
        Visibility = App.Current.Options.Demo?.StartsWith("media", StringComparison.Ordinal) == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The flyout is on screen, or not.</summary>
    public void SetActive(bool active) { }
}
