using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Somike.Engine;
using Somike.Services;
using Windows.Graphics;

namespace Somike.Tray;

/// <summary>One row of the app picker.</summary>
public sealed record FlyoutApp(string Id, string Name, string Glyph, ImageSource? Icon)
{
    public Visibility GlyphVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>The small panel at the tray icon. It is built once and then only hidden, so it opens at once.</summary>
public sealed partial class FlyoutWindow : Window
{
    private const double FlyoutWidth = 360, FlyoutMargin = 12;
    private const int OffScreen = -30000;
    private readonly EngineClient engine = App.Current.Engine;
    private readonly Dictionary<string, ImageSource> icons = [];
    private NativeRect anchor;
    private DateTimeOffset closedAt, volumeChangedAt;
    private bool filling, prepared;

    public FlyoutWindow()
    {
        InitializeComponent();
        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        Activated += (_, e) => { if (e.WindowActivationState == WindowActivationState.Deactivated && AppWindow.Position.X != OffScreen) Dismiss(); };
        // Alt+F4 hides it like any other way out.
        AppWindow.Closing += (_, e) => { e.Cancel = true; Dismiss(); };
    }

    public bool IsOpen { get; private set; }
    public bool ClosedJustNow => DateTimeOffset.Now - closedAt < TimeSpan.FromMilliseconds(300);

    /// <summary>Lays the content out where nobody sees it, so the first click is as fast as the next ones.</summary>
    public void Prepare()
    {
        if (prepared) return;
        prepared = true;
        Fill();
        AppWindow.MoveAndResize(new RectInt32(OffScreen, OffScreen, 540, 480));
        AppWindow.Show(false);
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => { if (!IsOpen) AppWindow.Hide(); });
        _ = LearnSongAsync();
    }

    /// <summary>Asks once what is playing, so that the flyout opens in its final height.</summary>
    private async Task LearnSongAsync()
    {
        NowPlaying.SetActive(true);
        await Task.Delay(1000);
        if (!IsOpen) NowPlaying.SetActive(false);
    }

    internal void Open(NativeRect icon, bool byKeyboard)
    {
        Prepare();
        anchor = icon;
        SetOpen(true);
        // One pass later the layout is final (the media card may just have appeared): the first thing seen is the end state.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!IsOpen) return;
            Place();
            AppWindow.Show(!App.Current.Options.Hidden);
            if (App.Current.Options.Hidden) return;
            Native.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
            (ControlsPanel.Visibility == Visibility.Visible ? (Control)LiveSwitch : SetupButton).Focus(byKeyboard ? FocusState.Keyboard : FocusState.Programmatic);
            // Moving to a screen with another scale resizes the window once more.
            DispatcherQueue.TryEnqueue(Place);
        });
    }

    public void Dismiss()
    {
        if (!IsOpen) return;
        closedAt = DateTimeOffset.Now;
        AppPicker.IsDropDownOpen = false;
        AppWindow.Hide();
        SetOpen(false);
    }

    private void SetOpen(bool open)
    {
        IsOpen = open;
        if (open)
        {
            engine.StateChanged += Fill;
            engine.IconsChanged += FillApps;
            engine.Level += OnLevel;
            Fill();
        }
        else
        {
            engine.StateChanged -= Fill;
            engine.IconsChanged -= FillApps;
            engine.Level -= OnLevel;
        }
        NowPlaying.FetchCovers = open && App.Current.Preferences.FetchCovers;
        NowPlaying.SetActive(open);
        App.Current.UpdateVisibility();
    }

    private void Place()
    {
        if (!IsOpen) return;
        var screen = FlyoutPlacement.Screen(anchor);
        int Pixels(double value) => (int)Math.Ceiling(value * screen.Scale);
        // The window is a little larger than its content: it has a border.
        int extraWidth = AppWindow.Size.Width - AppWindow.ClientSize.Width, extraHeight = AppWindow.Size.Height - AppWindow.ClientSize.Height;
        Root.Measure(new Windows.Foundation.Size(FlyoutWidth, double.PositiveInfinity));
        var r = FlyoutPlacement.Compute(anchor, screen.Monitor, screen.Work, screen.Taskbar, Pixels(FlyoutWidth) + extraWidth, Pixels(Root.DesiredSize.Height) + extraHeight, Pixels(FlyoutMargin));
        AppWindow.MoveAndResize(App.Current.Options.IsUnattended ? new RectInt32(OffScreen, OffScreen, r.Width, r.Height) : new RectInt32(r.Left, r.Top, r.Width, r.Height));
    }

    private void Fill()
    {
        filling = true;
        var state = engine.State;
        var status = Status.Of(state);
        var ready = state.Injector.Installed;
        if (!App.Current.Options.IsUnattended) Root.RequestedTheme = App.Current.Preferences.ElementTheme;
        ControlsPanel.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        SetupPanel.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        SetupText.Text = state.Setup.Busy ? "Connecting to your microphone." : "Somike is not connected to your microphone yet.";
        SetupButton.IsEnabled = !state.Setup.Busy;
        HeadlineText.Text = status.Headline;
        MicText.Text = Status.MicName(state);
        LiveSwitch.IsOn = state.Live.On;
        var live = state.Live.Phase == "live";
        // Invisible, not collapsed: the flyout keeps its height when the sound starts.
        LevelBar.Opacity = live ? 1 : 0;
        if (!live) LevelBar.Value = 0;
        ReplaceSwitch.IsOn = state.MuteMic;
        // While the slider moves, the answers of the engine are a few steps behind.
        if (DateTimeOffset.Now - volumeChangedAt > TimeSpan.FromMilliseconds(500)) VolumeSlider.Value = Math.Round(state.Gain * 100);
        VolumeText.Text = $"{VolumeSlider.Value:0} %";
        filling = false;
        FillApps();
    }

    private void FillApps()
    {
        filling = true;
        var apps = engine.State.Sources.Select(a => new FlyoutApp(a.Id, a.Name, a.System ? "\uE7F5" : "\uECAA", Icon(a.IconKey))).ToArray();
        // Replacing equal items would close an open list.
        if (AppPicker.ItemsSource is not FlyoutApp[] old || !old.SequenceEqual(apps)) AppPicker.ItemsSource = apps;
        AppPicker.SelectedItem = ((FlyoutApp[])AppPicker.ItemsSource).FirstOrDefault(a => a.Id == engine.State.SourceId);
        filling = false;
    }

    private ImageSource? Icon(string key)
    {
        if (icons.TryGetValue(key, out var known)) return known;
        if (!engine.Icons.TryGetValue(key, out var url)) return null;
        return icons[key] = new BitmapImage(new Uri(url));
    }

    private void OnLevel(double value) => LevelBar.Value = value;
    private void OnContentSizeChanged(object sender, SizeChangedEventArgs e) { if (AppWindow.IsVisible) Place(); }
    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; Dismiss(); }
    private void OnOpenWindow(object sender, RoutedEventArgs e) { Dismiss(); App.Current.ShowWindow(); }
    private void OnOpenSettings(object sender, RoutedEventArgs e) { Dismiss(); App.Current.ShowWindow("settings"); }
    private void OnLiveToggled(object sender, RoutedEventArgs e) { if (!filling) engine.Send("setLive", new { value = LiveSwitch.IsOn }); }
    private void OnReplaceToggled(object sender, RoutedEventArgs e) { if (!filling) engine.Send("setMuteMic", new { value = ReplaceSwitch.IsOn }); }

    private void OnAppPicked(object sender, SelectionChangedEventArgs e)
    {
        if (!filling && AppPicker.SelectedItem is FlyoutApp app && app.Id != engine.State.SourceId) engine.Send("selectSource", new { id = app.Id });
    }

    private void OnVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (filling || VolumeText is null) return;
        volumeChangedAt = DateTimeOffset.Now;
        VolumeText.Text = $"{e.NewValue:0} %";
        engine.Send("setGain", new { value = e.NewValue / 100 });
    }

    /// <summary>Development: the flyout as a picture, off screen.</summary>
    internal async Task CaptureAsync(string file, ElementTheme theme, int textScale)
    {
        Root.RequestedTheme = theme;
        Root.Background = Screenshot.Backdrop(theme);
        Prepare();
        SetOpen(true);
        engine.Send("ui.visible", new { value = true });
        AppWindow.Show(false);
        await Task.Delay(1200);
        Screenshot.ScaleText(Root, textScale);
        Place();
        await Task.Delay(500);
        await Screenshot.SaveAsync(Root, file);
    }
}
