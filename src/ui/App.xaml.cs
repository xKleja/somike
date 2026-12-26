using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Somike.Engine;
using Somike.Pages;
using Somike.Services;
using Somike.Tray;

namespace Somike;

public partial class App : Application
{
    private readonly SingleInstance? instance;
    private TrayController? tray;
    private AutoStop? autoStop;
    private DispatcherQueueTimer? updateTimer;
    private string? updateAvailable;
    private bool uiVisible;
    private int ending;

    public static new App Current => (App)Application.Current;
    public EngineClient Engine { get; private set; } = null!;
    public LaunchOptions Options { get; }
    public AppPreferences Preferences { get; private set; } = new();
    public MainWindow Window { get; private set; } = null!;

    /// <summary>
    /// The newer version, for example "2.1.0", or null. Set it on the UI thread: a dot appears on Settings and an item
    /// in the tray menu. There is no notification.
    /// </summary>
    public string? UpdateAvailable
    {
        get => updateAvailable;
        set { if (updateAvailable == value) return; updateAvailable = value; UpdateAvailableChanged?.Invoke(); }
    }
    public event Action? UpdateAvailableChanged;

    /// <summary>The window or the tray flyout is on screen.</summary>
    public bool IsUiVisible => Window?.IsOnScreen == true || tray?.IsFlyoutVisible == true;

    public App()
    {
        Options = LaunchOptions.Parse(Environment.GetCommandLineArgs().Skip(1).ToArray());
        if (Options.Demo is not null) CrashLog.Folder = Path.Combine(Path.GetTempPath(), "Somike demo");
        UnhandledException += (_, e) => Fail(e.Exception, e.Message);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Fail(e.ExceptionObject as Exception, "Unhandled");
        if (Options.Screenshot is null)
        {
            instance = SingleInstance.Start(Options, out var exitCode);
            if (instance is null) Native.EndProcess(exitCode);
        }
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        SynchronizationContext.SetSynchronizationContext(new GuardedContext(SynchronizationContext.Current!, e => Fail(e, "Unhandled on the UI thread")));
        try { Launch(); }
        catch (Exception e) { Fail(e, "Start failed"); }
    }

    private void Launch()
    {
        if (Options.Demo == "crash") throw new InvalidOperationException("Test crash in OnLaunched");
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        Preferences = AppPreferences.Load(Options.Demo is null ? Path.Combine(CrashLog.Folder, "ui.json") : null);
        if (CreateEngine() is not { } engine) { Native.EndProcess(1); return; }
        Engine = new EngineClient(engine, dispatcher);
        Window = new MainWindow();
        Engine.Send("ready", new { hwnd = (long)WinRT.Interop.WindowNative.GetWindowHandle(Window) });
        if (Options.Demo == "crash-async") CrashLater();
        if (Options.Demo == "update") UpdateAvailable = "2.1.0";
        if (Options.Screenshot is { } file) { Capture(file); return; }

        autoStop = new AutoStop(Engine, Preferences, dispatcher);
        tray = new TrayController(instance!, dispatcher);
        WatchForUpdates(dispatcher);
        if (Options.TrayCheck is { } report) { CheckTray(report); return; }
        if (Options.Live) Engine.Send("setLive", new { value = true });
        if (!Options.Tray) ShowWindow();
        // Queued: the other Somike waits for the answer to its message, not for the window.
        instance!.CommandReceived += command => dispatcher.TryEnqueue(() =>
        {
            if (command.HasFlag(AppCommand.Live)) Engine.Send("setLive", new { value = true });
            if (command.HasFlag(AppCommand.Show)) ShowWindow();
        });
    }

    /// <summary>Asks at most once a day, and only if the user wants it. The result is a dot, never a message.</summary>
    private void WatchForUpdates(DispatcherQueue dispatcher)
    {
        var updates = UpdateChecker.Shared;
        updates.PropertyChanged += (_, _) => UpdateAvailable = updates.Available?.Version.ToString() ?? (Options.Demo == "update" ? UpdateAvailable : null);
        updateTimer = dispatcher.CreateTimer();
        updateTimer.Interval = TimeSpan.FromHours(1);
        updateTimer.Tick += (_, _) => _ = updates.CheckIfDueAsync();
        updateTimer.Start();
        _ = updates.CheckIfDueAsync();
    }

    public void ShowWindow(string? page = null)
    {
        if (ending != 0) return;
        if (page is not null) Window.Navigate(page);
        Window.Present();
        UpdateVisibility();
    }

    /// <summary>The close button: Somike stays in the tray, or ends if the user prefers that.</summary>
    internal void OnWindowClosing()
    {
        if (!Preferences.CloseToTray) { Quit(); return; }
        Window.SavePlacement();
        Window.AppWindow.Hide();
        UpdateVisibility();
        if (Preferences.TrayHintShown) return;
        Preferences.TrayHintShown = true;
        Notifications.Show("Somike is still running", "Its icon is next to the clock. Right-click the icon to quit.");
    }

    /// <summary>The engine sends levels only while someone can see them.</summary>
    internal void UpdateVisibility()
    {
        if (Engine is null || ending != 0) return;
        MicPage.SetWindowVisible(Window?.IsOnScreen == true);
        if (IsUiVisible == uiVisible) return;
        uiVisible = !uiVisible;
        Engine.Send("ui.visible", new { value = uiVisible });
    }

    /// <summary>The only way out. Runs once: stops the engine, removes the icon, then lets a waiting setup program go on.</summary>
    public void Quit()
    {
        if (Interlocked.Exchange(ref ending, 1) != 0) return;
        // If anything hangs, the process still ends: the setup program and sign-out wait for it.
        new Thread(() => { Thread.Sleep(8000); Native.EndProcess(1); }) { IsBackground = true }.Start();
        Window?.SavePlacement();
        autoStop?.Dispose();
        tray?.Dispose();
        Engine?.Dispose();
        instance?.Dispose();
        // Everything is saved and the audio has stopped. Taking the XAML windows apart now hangs or fails fast now and then
        // when the flyout was open, so the process ends here instead.
        Native.EndProcess(0);
    }

    /// <summary>An error nobody handled: write it down, stop the audio, remove the icon, say so and end.</summary>
    private void Fail(Exception? exception, string message)
    {
        CrashLog.Write(exception, message);
        if (Interlocked.Exchange(ref ending, 1) != 0) return;
        tray?.Icon.Dispose();
        // On another thread and with a limit, because the engine itself may be the reason.
        if (Engine is { } engine) Task.Run(engine.Dispose).Wait(TimeSpan.FromSeconds(3));
        Tell("Somike stopped because of an error.\n\nDetails are in " + Path.Combine(CrashLog.Folder, "crash.log"));
        Native.EndProcess(1);
    }

    private IEngine? CreateEngine()
    {
        if (Options.Demo is { } scenario && scenario != "noengine") return new DemoEngine(scenario);
        try { return new NativeEngine(); }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or InvalidOperationException)
        {
            CrashLog.Write(e, "Engine not started");
            Tell(NativeEngine.IsAvailable
                ? "The audio engine did not start.\n\nRestart the PC. If that does not help, install Somike again."
                : "A file is missing: somike_engine.dll.\n\nInstall Somike again. Your settings are kept.");
            return null;
        }
    }

    private void Tell(string text)
    {
        if (!Options.IsUnattended) _ = Native.MessageBox(0, text, "Somike", Native.MB_ICONERROR | Native.MB_SETFOREGROUND);
    }

    private async void Capture(string file)
    {
        if (Options.Page == "flyout") await new FlyoutWindow().CaptureAsync(file, Options.Theme == "light" ? ElementTheme.Light : ElementTheme.Dark, Options.TextScale);
        else await Window.CaptureAsync(file);
        Quit();
    }

    /// <summary>Development: the icon is on the taskbar for a second; the file says what Windows thinks of it.</summary>
    private async void CheckTray(string file)
    {
        await Task.Delay(1000);
        var found = tray!.Icon.TryGetRect(out var r);
        File.WriteAllText(file, $"added={tray.Icon.IsAdded} rect={found} {r.Left},{r.Top} {r.Width}x{r.Height} iconSize={TrayImage.Size} color={TrayImage.Color:X8} {Status.Of(StatusFeed.Current.State)}");
        Quit();
    }

    private static async void CrashLater()
    {
        await Task.Delay(300);
        throw new InvalidOperationException("Test crash in async void");
    }
}
