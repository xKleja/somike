using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Somike.Pages;
using Somike.Services;
using Somike.Tray;
using Windows.Graphics;

namespace Somike;

public sealed partial class MainWindow : Window
{
    private const int DefaultWidth = 1000, DefaultHeight = 720, MinimumSide = 500;
    private readonly DispatcherQueueTimer messageTimer;
    // Kept: it raises the event only while it lives.
    private readonly Windows.UI.ViewManagement.UISettings windows = new();
    private bool settingsWanted, selecting, placed;
    private double scale;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(IconFile);
        messageTimer = DispatcherQueue.CreateTimer();
        messageTimer.IsRepeating = false;
        messageTimer.Interval = TimeSpan.FromSeconds(5);
        messageTimer.Tick += (_, _) => MessageBar.IsOpen = false;

        var app = App.Current;
        app.Engine.Toast += ShowMessage;
        app.Preferences.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppPreferences.Theme)) ApplyTheme(app.Preferences.ElementTheme);
            if (e.PropertyName == nameof(AppPreferences.ShowInTaskbar)) ApplyTaskbar();
        };
        app.UpdateAvailableChanged += ShowUpdateDot;
        ApplyTheme(app.Options.Theme switch { "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => app.Preferences.ElementTheme });
        ScaleNavigation(app.Options.TextScale > 100 ? app.Options.TextScale / 100.0 : windows.TextScaleFactor);
        windows.TextScaleFactorChanged += (s, _) => DispatcherQueue.TryEnqueue(() => ScaleNavigation(s.TextScaleFactor));
        AppWindow.Closing += (_, e) => { e.Cancel = true; app.OnWindowClosing(); };
        AppWindow.Changed += (_, e) => { if (e.DidVisibilityChange || e.DidPresenterChange || e.DidSizeChange) { HideWhenMinimized(); app.UpdateVisibility(); } };
        Root.Loaded += (_, _) => { OnScale(); Root.XamlRoot.Changed += (_, _) => OnScale(); };
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPointerPressed), handledEventsToo: true);
        // XAML does not know this key by name.
        var back = new KeyboardAccelerator { Key = Windows.System.VirtualKey.GoBack };
        back.Invoked += OnBackKey;
        Root.KeyboardAccelerators.Add(back);
        Screenshot.Dialogs["message"] = () => ShowMessage("Added 1 sound", false);
        Screenshot.Dialogs["error"] = () => ShowMessage("The sound could not be read. Try an MP3 or WAV file.", true);
        Navigate(app.Options.Page);
    }

    private static string IconFile => Path.Combine(AppContext.BaseDirectory, "Assets", "Somike.ico");
    private double WindowScale => Native.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;

    /// <summary>On the desktop, not hidden and not minimised.</summary>
    public bool IsOnScreen => AppWindow.IsVisible && AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };

    /// <summary>Puts the window on the desktop and in front.</summary>
    public void Present()
    {
        ApplyTaskbar();
        // Before showing it: a window that appears minimised would go straight back to the tray without a taskbar button.
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } minimized) minimized.Restore(false);
        if (App.Current.Options.IsUnattended) { AppWindow.Move(new PointInt32(-30000, -30000)); AppWindow.Show(false); return; }
        Place();
        AppWindow.Show();
        Activate();
        Native.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    /// <summary>With or without a taskbar button and a place in Alt+Tab.</summary>
    private void ApplyTaskbar()
    {
        var shown = App.Current.Preferences.ShowInTaskbar && !App.Current.Options.IsUnattended;
        var window = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.IsShownInSwitchers = shown;
        Native.SetToolWindow(window, !shown);
        if (AppWindow.IsVisible) Native.SetTaskbarButton(window, shown);
    }

    /// <summary>Without a taskbar button a minimised window could not be found again; the tray is its place then.</summary>
    private void HideWhenMinimized()
    {
        if (!App.Current.Preferences.ShowInTaskbar && AppWindow.IsVisible && !IsOnScreen) AppWindow.Hide();
    }

    public void SavePlacement()
    {
        if (!placed || AppWindow.Presenter is not OverlappedPresenter presenter) return;
        var preferences = App.Current.Preferences;
        var maximized = presenter.State == OverlappedPresenterState.Maximized;
        // A minimised or maximised window has no size of its own worth keeping.
        if (presenter.State == OverlappedPresenterState.Restored || preferences.Window is null)
            preferences.Window = new(AppWindow.Position.X, AppWindow.Position.Y, (int)Math.Round(AppWindow.Size.Width / WindowScale), (int)Math.Round(AppWindow.Size.Height / WindowScale), maximized);
        else preferences.Window = preferences.Window with { Maximized = maximized || (presenter.State == OverlappedPresenterState.Minimized && preferences.Window.Maximized) };
    }

    private void Place()
    {
        if (placed) return;
        placed = true;
        var saved = App.Current.Preferences.Window;
        // A monitor that is gone: fall back to the main one.
        var work = (saved is null ? DisplayArea.Primary : DisplayArea.GetFromPoint(new PointInt32(saved.X + saved.Width / 2, saved.Y + 20), DisplayAreaFallback.Primary)).WorkArea;
        // Go to the right screen first: only then is its scale known.
        AppWindow.Move(new PointInt32(work.X, work.Y));
        var r = Fit(saved, work, WindowScale);
        AppWindow.MoveAndResize(r);
        if (saved?.Maximized == true && AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
    }

    /// <summary>The saved place, moved and shrunk until it lies inside the screen; centred without one.</summary>
    internal static RectInt32 Fit(WindowPlacement? saved, RectInt32 work, double scale)
    {
        int Side(int wanted, int available) => Math.Min((int)(Math.Max(wanted, MinimumSide) * scale), available);
        int width = Side(saved?.Width ?? DefaultWidth, work.Width), height = Side(saved?.Height ?? DefaultHeight, work.Height);
        return new RectInt32(
            saved is null ? work.X + (work.Width - width) / 2 : Math.Clamp(saved.X, work.X, work.X + work.Width - width),
            saved is null ? work.Y + (work.Height - height) / 2 : Math.Clamp(saved.Y, work.Y, work.Y + work.Height - height), width, height);
    }

    private void OnScale()
    {
        if (Root.XamlRoot.RasterizationScale == scale) return;
        scale = Root.XamlRoot.RasterizationScale;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(MinimumSide * scale);
            presenter.PreferredMinimumHeight = (int)(MinimumSide * scale);
        }
        // The .ico holds a hand-drawn picture for this very size; scaling the large one would blur it.
        LoadTitleIcon((int)Math.Round(16 * scale));
    }

    private async void LoadTitleIcon(int pixels)
    {
        using var stream = File.OpenRead(IconFile).AsRandomAccessStream();
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        var frame = await decoder.GetFrameAsync(0);
        for (uint i = 1; i < decoder.FrameCount && frame.PixelWidth < pixels; i++) frame = await decoder.GetFrameAsync(i);
        var bitmap = await frame.GetSoftwareBitmapAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        var source = new SoftwareBitmapSource();
        await source.SetBitmapAsync(bitmap);
        AppTitleBar.IconSource = new ImageIconSource { ImageSource = source };
    }

    private void ApplyTheme(ElementTheme theme)
    {
        Root.RequestedTheme = theme;
        AppWindow.TitleBar.PreferredTheme = theme switch { ElementTheme.Light => TitleBarTheme.Light, ElementTheme.Dark => TitleBarTheme.Dark, _ => TitleBarTheme.UseDefaultAppMode };
    }

    /// <summary>
    /// NavigationView enlarges only its text with the Windows text size. Rows and icons follow here, icons up to
    /// what the narrow pane has room for.
    /// </summary>
    private void ScaleNavigation(double text)
    {
        Nav.Resources["NavigationViewItemOnLeftMinHeight"] = 36 + 16 * (text - 1);
        Nav.Resources["NavigationViewItemOnLeftIconBoxHeight"] = Math.Min(24, 16 + 8 * (text - 1));
        if (!Nav.IsLoaded) return;
        // Theme resources are read again only when the theme changes.
        Nav.RequestedTheme = Nav.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        Nav.RequestedTheme = ElementTheme.Default;
    }

    // Navigation

    /// <summary>home, mic, settings, or a page below Home: soundboard.</summary>
    public void Navigate(string tag)
    {
        settingsWanted = tag == "settings" && Nav.SettingsItem is null;
        if (tag == "soundboard") { OpenBelowHome(typeof(SoundboardPage)); return; }
        Nav.SelectedItem = tag == "settings" && Nav.SettingsItem is { } settings ? settings
            : Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag) ?? Nav.MenuItems[0];
        // Home is already selected while one of its sub-pages is open.
        if (tag == "home") GoBack();
    }

    private void OnNavigate(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (selecting) return;
        Open(args.IsSettingsSelected ? typeof(SettingsPage) : (args.SelectedItem as NavigationViewItem)?.Tag is "mic" ? typeof(MicPage) : typeof(HomePage),
            args.RecommendedNavigationTransitionInfo, below: false);
    }

    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (!args.IsSettingsInvoked && args.InvokedItemContainer?.Tag is "home") GoBack();
    }

    private void OpenBelowHome(Type page)
    {
        selecting = true;
        Nav.SelectedItem = Nav.MenuItems[0];
        selecting = false;
        Open(page, new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromRight }, below: true);
    }

    private void Open(Type page, NavigationTransitionInfo transition, bool below)
    {
        if (PageFrame.CurrentSourcePageType == page) return;
        PageFrame.Navigate(page, null, transition);
        PageFrame.BackStack.Clear();
        if (below) PageFrame.BackStack.Add(new PageStackEntry(typeof(HomePage), null, null));
        AppTitleBar.IsBackButtonVisible = below;
    }

    private bool GoBack()
    {
        if (!PageFrame.CanGoBack) return false;
        PageFrame.GoBack();
        PageFrame.ForwardStack.Clear();
        AppTitleBar.IsBackButtonVisible = false;
        return true;
    }

    private void OnBackRequested(TitleBar sender, object args) => GoBack();
    private void OnBackKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) => args.Handled = GoBack();
    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(Root).Properties.PointerUpdateKind == PointerUpdateKind.XButton1Pressed) e.Handled = GoBack();
    }

    private void OnNavLoaded(object sender, RoutedEventArgs e)
    {
        if (settingsWanted) Navigate("settings");
        ShowUpdateDot();
        ShowPaneButton();
    }

    private void OnPaneToggle(TitleBar sender, object args) => Nav.IsPaneOpen = !Nav.IsPaneOpen;
    private void OnDisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args) => ShowPaneButton();
    private void ShowPaneButton() => AppTitleBar.IsPaneToggleButtonVisible = Nav.DisplayMode != NavigationViewDisplayMode.Expanded;

    private void ShowUpdateDot()
    {
        if (Nav.SettingsItem is not NavigationViewItem settings) return;
        var update = App.Current.UpdateAvailable is not null;
        settings.InfoBadge = update ? new InfoBadge() : null;
        AutomationProperties.SetName(settings, update ? "Settings, update available" : "Settings");
    }

    // Messages from the engine

    private void ShowMessage(string text, bool isError)
    {
        if (text.Length == 0) return;
        MessageBar.Severity = isError ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        MessageBar.Message = text;
        MessageBar.IsOpen = true;
        messageTimer.Stop();
        // An error stays until it is read.
        if (!isError) messageTimer.Start();
    }

    private void OnMessageClosed(InfoBar sender, InfoBarClosedEventArgs args) => messageTimer.Stop();

    /// <summary>Development: renders the window off screen, without taking focus.</summary>
    public async Task CaptureAsync(string file)
    {
        var o = App.Current.Options;
        var theme = o.Theme == "light" ? ElementTheme.Light : ElementTheme.Dark;
        ApplyTheme(theme);
        Root.Background = Screenshot.Backdrop(theme);
        AppWindow.IsShownInSwitchers = false;
        AppWindow.Move(new PointInt32(-30000, -30000));
        AppWindow.Show(false);
        await Task.Delay(300);
        // The window is larger than its content by an invisible border; measure it rather than assume it.
        int Missing(int wanted, int fallback, double now) => (int)Math.Round(((wanted > 0 ? wanted : fallback) - now) * WindowScale);
        AppWindow.Resize(new SizeInt32(AppWindow.Size.Width + Missing(o.Width, DefaultWidth, Root.ActualWidth), AppWindow.Size.Height + Missing(o.Height, DefaultHeight, Root.ActualHeight)));
        await Task.Delay(1300);
        if (o.Dialog is { } name)
        {
            if (!Screenshot.Dialogs.TryGetValue(name, out var open)) throw new ArgumentException($"No dialog '{name}'. Known: {string.Join(", ", Screenshot.Dialogs.Keys)}");
            open();
            await Task.Delay(700);
        }
        if (o.TextScale > 100) { Screenshot.ScaleText(Root, o.TextScale); await Task.Delay(400); }
        await Screenshot.SaveAsync(Root, file);
    }
}
