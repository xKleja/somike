using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Somike.Controls;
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
    private readonly MediaWindow media;
    private NativeRect anchor;
    private DateTimeOffset closedAt, volumeChangedAt;
    private bool filling, prepared;

    public FlyoutWindow()
    {
        InitializeComponent();
        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        Native.SetToolWindow(Handle, true);
        media = new MediaWindow(Dismiss);
        media.Card.HasTrackChanged += () => { if (AppWindow.IsVisible) Place(); };
        PanelFocus.Link(Root, back => { if (media.AppWindow.IsVisible) PanelFocus.Enter(media, media.Panel, back); return media.AppWindow.IsVisible; });
        PanelFocus.Link(media.Panel, back => { PanelFocus.Enter(this, Root, back); return true; });
        // Another display scale: the size in pixels changes, the layout does not.
        Root.Loaded += (_, _) =>
        {
            var scale = Root.XamlRoot.RasterizationScale;
            Root.XamlRoot.Changed += (root, _) => { if (root.RasterizationScale != scale) { scale = root.RasterizationScale; if (AppWindow.IsVisible) Place(); } };
        };
        Activated += OnActivated;
        media.Activated += OnActivated;
        // Alt+F4 hides it like any other way out.
        AppWindow.Closing += (_, e) => { e.Cancel = true; Dismiss(); };
    }

    /// <summary>A click outside closes both panels; going from one to the other does not.</summary>
    private void OnActivated(object sender, WindowActivatedEventArgs e)
    {
        if (e.WindowActivationState != WindowActivationState.Deactivated || AppWindow.Position.X == OffScreen) return;
        // Later: between two windows Windows reports for a moment that none is in front.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            var front = Native.GetForegroundWindow();
            if (front != Handle && front != media.Handle) Dismiss();
        });
    }

    private nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);
    public bool IsOpen { get; private set; }
    public bool ClosedJustNow => DateTimeOffset.Now - closedAt < TimeSpan.FromMilliseconds(300);

    /// <summary>Lays the content out where nobody sees it, so the first click is as fast as the next ones.</summary>
    public void Prepare()
    {
        if (prepared) return;
        prepared = true;
        Fill();
        AppWindow.MoveAndResize(new RectInt32(OffScreen, OffScreen, 540, 480));
        media.AppWindow.MoveAndResize(new RectInt32(OffScreen, OffScreen, 540, 320));
        AppWindow.Show(false);
        media.AppWindow.Show(false);
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => { if (!IsOpen) { AppWindow.Hide(); media.AppWindow.Hide(); } });
        _ = LearnSongAsync();
    }

    /// <summary>Asks once what is playing, so that the media card is there from the first moment.</summary>
    private async Task LearnSongAsync()
    {
        media.Card.SetActive(true);
        await Task.Delay(1000);
        if (!IsOpen) media.Card.SetActive(false);
    }

    internal void Open(NativeRect icon, bool byKeyboard)
    {
        Prepare();
        anchor = icon;
        Native.SetToolWindow(Handle, true);
        Native.SetToolWindow(media.Handle, true);
        SetOpen(true);
        // One pass later the layout is final (the media card may just have appeared): the first thing seen is the end state.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!IsOpen) return;
            Place();
            AppWindow.Show(!App.Current.Options.Hidden);
            Place();
            if (App.Current.Options.Hidden) return;
            Native.SetForegroundWindow(Handle);
            (ControlsPanel.Visibility == Visibility.Visible ? StartButton : SetupButton).Focus(byKeyboard ? FocusState.Keyboard : FocusState.Programmatic);
            // Moving to a screen with another scale resizes the window once more.
            DispatcherQueue.TryEnqueue(Place);
        });
    }

    public void Dismiss()
    {
        if (!IsOpen) return;
        closedAt = DateTimeOffset.Now;
        AppPicker.IsDropDownOpen = false;
        SetOpen(false);
        // The card first: hiding the controls alone would put the card in front for a moment.
        media.AppWindow.Hide();
        AppWindow.Hide();
    }

    private void SetOpen(bool open)
    {
        IsOpen = open;
        if (open)
        {
            StatusFeed.Current.Changed += Fill;
            engine.IconsChanged += FillApps;
            engine.Level += OnLevel;
            Fill();
        }
        else
        {
            StatusFeed.Current.Changed -= Fill;
            engine.IconsChanged -= FillApps;
            engine.Level -= OnLevel;
        }
        media.Card.FetchCovers = open && App.Current.Preferences.FetchCovers;
        media.Card.SetActive(open);
        App.Current.UpdateVisibility();
    }

    private void Place()
    {
        if (!IsOpen) return;
        var screen = FlyoutPlacement.Screen(anchor);
        int Pixels(double value) => (int)Math.Ceiling(value * screen.Scale);
        // The window is a little larger than its content: it has a border.
        int extraWidth = AppWindow.Size.Width - AppWindow.ClientSize.Width, extraHeight = AppWindow.Size.Height - AppWindow.ClientSize.Height;
        int Height(FrameworkElement panel) { panel.Measure(new Windows.Foundation.Size(FlyoutWidth, double.PositiveInfinity)); return Pixels(panel.DesiredSize.Height) + extraHeight; }
        var wanted = media.Card.HasTrack ? Height(media.Panel) : 0;
        var (controls, card) = FlyoutPlacement.Compute(anchor, screen.Monitor, screen.Work, screen.Taskbar, Pixels(FlyoutWidth) + extraWidth, Height(Root), wanted, Pixels(FlyoutMargin));
        // The measuring above allowed any height; the real layout has to know when there is less.
        Root.InvalidateMeasure();
        Move(this, controls);
        if (card is { } place)
        {
            Move(media, place);
            if (AppWindow.IsVisible && !media.AppWindow.IsVisible) media.AppWindow.Show(false);
        }
        else if (media.AppWindow.IsVisible)
        {
            // The song ended while its card had the focus: stay open.
            if (Native.GetForegroundWindow() == media.Handle) Native.SetForegroundWindow(Handle);
            media.AppWindow.Hide();
        }
        static void Move(Window window, NativeRect r)
        {
            var (x, y) = App.Current.Options.IsUnattended ? (OffScreen, OffScreen) : (r.Left, r.Top);
            window.AppWindow.MoveAndResize(new RectInt32(x, y, r.Width, r.Height));
        }
    }

    private void Fill()
    {
        filling = true;
        var state = StatusFeed.Current.State;
        var ready = state.Injector.Installed;
        if (!App.Current.Options.IsUnattended) Root.RequestedTheme = media.Panel.RequestedTheme = App.Current.Preferences.ElementTheme;
        ControlsPanel.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        SetupPanel.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        SetupText.Text = state.Setup.Busy ? "Setting up your microphone." : "Somike is not set up on this microphone yet.";
        SetupButton.IsEnabled = !state.Setup.Busy;
        TitleText.Text = StatusText.Title(state, 14);
        DetailText.Text = StatusText.Detail(state);
        StartButton.Content = state.Live.On ? "Stop" : "Start";
        StartButton.Style = (Style)Application.Current.Resources[state.Live.On ? "DefaultButtonStyle" : "AccentButtonStyle"];
        StartButton.IsEnabled = state.Live.On || state.SourceId.Length > 0;
        if (state.Live.Phase != "live") LevelBar.Clear();
        VoiceSwitch.IsOn = !state.MuteMic;
        // While the slider moves, the answers of the engine are a few steps behind.
        if (DateTimeOffset.Now - volumeChangedAt > TimeSpan.FromMilliseconds(500)) VolumeSlider.Value = Math.Round(state.Gain * 100);
        VolumeText.Text = $"{VolumeSlider.Value:0}%";
        filling = false;
        FillApps();
    }

    private void FillApps()
    {
        filling = true;
        var apps = StatusFeed.Current.State.Sources.Select(a => new FlyoutApp(a.Id, a.Name, a.System ? "\uE7F5" : "\uECAA", a.System ? null : AppIcon.Find(a.IconKey))).ToArray();
        // Replacing equal items would close an open list.
        if (AppPicker.ItemsSource is not FlyoutApp[] old || !old.SequenceEqual(apps)) AppPicker.ItemsSource = apps;
        AppPicker.SelectedItem = ((FlyoutApp[])AppPicker.ItemsSource).FirstOrDefault(a => a.Id == StatusFeed.Current.State.SourceId);
        filling = false;
    }

    private void OnLevel(double value) => LevelBar.Value = value;
    private void OnContentSizeChanged(object sender, SizeChangedEventArgs e) { if (AppWindow.IsVisible) Place(); }
    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; Dismiss(); }
    private void OnOpenWindow(object sender, RoutedEventArgs e) { App.Current.ShowWindow(); Dismiss(); }
    private void OnOpenSettings(object sender, RoutedEventArgs e) { App.Current.ShowWindow("settings"); Dismiss(); }
    private void OnStart(object sender, RoutedEventArgs e) => engine.Send("setLive", new { value = !engine.State.Live.On });
    private void OnVoiceToggled(object sender, RoutedEventArgs e) { if (!filling) engine.Send("setMuteMic", new { value = !VoiceSwitch.IsOn }); }

    private void OnAppPicked(object sender, SelectionChangedEventArgs e)
    {
        if (!filling && AppPicker.SelectedItem is FlyoutApp app && app.Id != engine.State.SourceId) engine.Send("selectSource", new { id = app.Id });
    }

    private void OnVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (filling || VolumeText is null) return;
        volumeChangedAt = DateTimeOffset.Now;
        VolumeText.Text = $"{e.NewValue:0}%";
        engine.Send("setGain", new { value = e.NewValue / 100 });
    }

    /// <summary>Development: the flyout as a picture, off screen.</summary>
    internal async Task CaptureAsync(string file, ElementTheme theme, int textScale)
    {
        Root.RequestedTheme = media.Panel.RequestedTheme = theme;
        Root.Background = media.Panel.Background = Screenshot.Backdrop(theme);
        Prepare();
        SetOpen(true);
        engine.Send("ui.visible", new { value = true });
        AppWindow.Show(false);
        await Task.Delay(1200);
        Screenshot.ScaleText(Root, textScale);
        Screenshot.ScaleText(media.Panel, textScale);
        Place();
        await Task.Delay(500);
        await Screenshot.SaveAsync(Root, file);
        if (media.Card.HasTrack) await Screenshot.SaveAsync(media.Panel, System.IO.Path.ChangeExtension(file, ".media.png"));
    }
}
