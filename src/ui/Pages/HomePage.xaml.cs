using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Somike.Engine;
using Somike.Services;

namespace Somike.Pages;

/// <summary>The everyday screen: which app others hear, on or off, how loud.</summary>
public sealed partial class HomePage : Page, INotifyPropertyChanged
{
    private static EngineClient Engine => App.Current.Engine;
    // True while the engine state is written into the controls: their events are not the user's.
    private bool applying = true;
    // Measures text without showing it, with the font and size of the title.
    private readonly TextBlock ruler = new() { TextWrapping = TextWrapping.Wrap };
    private bool buttonBelow;
    private int titleLines = 1;

    public HomePage()
    {
        InitializeComponent();
        ruler.Style = StatusTitle.Style;
        Loaded += (_, _) => { Engine.StateChanged += Refresh; Engine.Level += OnLevel; Refresh(); };
        Unloaded += (_, _) => { Engine.StateChanged -= Refresh; Engine.Level -= OnLevel; };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public HomeView View { get; private set; } = HomeView.From(Engine.State);
    public ObservableCollection<AppRow> Rows { get; } = [];

    private void Refresh()
    {
        applying = true;
        var before = View;
        View = HomeView.From(Engine.State);
        if (View != before) PropertyChanged?.Invoke(this, new(nameof(View)));
        FitTitle();
        AppRow.Update(Rows, Engine.State.Sources);
        var chosen = Rows.FirstOrDefault(r => r.Id == Engine.State.SourceId);
        if (!ReferenceEquals(Apps.SelectedItem, chosen))
        {
            Apps.SelectedItem = chosen;
            if (chosen is not null) Apps.ScrollIntoView(chosen);
        }
        if (!View.Live) Meter.Clear();
        applying = false;
        if (before.Title.Length > 0 && View.Title != before.Title)
            FrameworkElementAutomationPeer.FromElement(StatusTitle)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // Inside the card: without its padding, its border and a little for rounding.
    private double Space => Card.ActualWidth - Card.Padding.Left - Card.Padding.Right - 4;

    private void OnSpaceChanged(object sender, SizeChangedEventArgs e)
    {
        var space = Space;
        if (space <= 0 || LevelLabel.ActualHeight <= 0) return;
        // Beside the icon (40) and the button (at least 120), with two gaps of 16.
        var longest = Measure("Others hear all system audio, not your voice").Width;
        buttonBelow = longest > space - 40 - 32 - Math.Max(SwitchButton.DesiredSize.Width, 120);
        titleLines = longest > space - 40 - 16 ? 2 : 1;
        // The picker is as wide as this at most, whatever the names of the microphones.
        const double picker = 320;
        MicPicker.Width = Math.Min(picker, Math.Max(space - MicLabel.ActualWidth - 12, 0));
        var voiceBelow = MicLabel.ActualWidth + 12 + picker + 24 + SendVoice.ActualWidth > space;
        VisualStateManager.GoToState(this, buttonBelow ? "ButtonBelow" : "ButtonBeside", false);
        VisualStateManager.GoToState(this, voiceBelow ? "VoiceBelow" : "VoiceBeside", false);
        // Room for the usual longest title and one line of detail: the button stays put when the state changes.
        StatusBlock.MinHeight = Measure(titleLines == 2 ? "A\nA" : "A").Height + LevelLabel.ActualHeight;
        FitTitle();
    }

    /// <summary>The title keeps its number of lines: only the name of the app gets shorter.</summary>
    private void FitTitle()
    {
        var space = Space - 40 - 16 - (buttonBelow ? 0 : 16 + Math.Max(SwitchButton.DesiredSize.Width, 120));
        var title = View.Title;
        if (space > 0)
        {
            var most = Measure(titleLines == 2 ? "A\nA" : "A").Height + 1;
            for (var name = 24; name >= 6 && Measure(title, space).Height > most; name -= 3) title = StatusText.Title(Engine.State, name);
        }
        if (StatusTitle.Text != title) StatusTitle.Text = title;
    }

    private Windows.Foundation.Size Measure(string text, double width = double.PositiveInfinity)
    {
        ruler.FontSize = StatusTitle.FontSize;
        ruler.Text = text;
        ruler.Measure(new(width, double.PositiveInfinity));
        return ruler.DesiredSize;
    }

    // The square root spreads quiet sound over more of the bar.
    private void OnLevel(double value) => Meter.Value = View.Live ? Math.Sqrt(Math.Max(value, 0)) : 0;

    private void OnSwitch(object sender, RoutedEventArgs e) => Engine.Send("setLive", new { value = !View.On });
    private void OnVolume(double percent) => Engine.Send("setGain", new { value = percent / 100 });
    private void OnSoundboard(object sender, RoutedEventArgs e) => App.Current.Window.Navigate("soundboard");
    private void OnResetVolume(object sender, RoutedEventArgs e) => Volume.Reset();

    /// <summary>Remembered apps can be taken off the list while they are closed.</summary>
    private void OnAppMenu(UIElement sender, ContextRequestedEventArgs e)
    {
        var row = (e.OriginalSource as ListViewItem)?.Content as AppRow ?? (e.OriginalSource as FrameworkElement)?.DataContext as AppRow;
        if (row is null || row.App.Running || row.App.System) return;
        var remove = new MenuFlyoutItem { Text = "Remove from the list", Icon = new FontIcon { Glyph = "\uE74D" } };
        remove.Click += (_, _) => Engine.Send("forgetSource", new { id = row.Id });
        var menu = new MenuFlyout { Items = { remove } };
        if (e.TryGetPosition(Apps, out var point)) menu.ShowAt(Apps, point); else menu.ShowAt((FrameworkElement)e.OriginalSource);
        e.Handled = true;
    }

    private void OnAppSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!applying && Apps.SelectedItem is AppRow row) Engine.Send("selectSource", new { id = row.Id });
    }

    private void OnSendVoice(object sender, RoutedEventArgs e)
    {
        if (!applying) Engine.Send("setMuteMic", new { value = !((ToggleSwitch)sender).IsOn });
    }

    private string PageTitle(bool setup) => setup ? "Set up Somike" : "Home";
    private Visibility ShowMain(HomeView view) => Show(view.Ready && !view.Setup);
    private Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    private Visibility ShowText(string text) => text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    private string SwitchText(bool on) => on ? "Stop" : "Start";
    private Style SwitchStyle(bool on) => (Style)Application.Current.Resources[on ? "DefaultButtonStyle" : "AccentButtonStyle"];
    private double Percent(double gain) => gain * 100;
    private bool IsChanged(double percent) => Math.Round(percent) != 100;
}
