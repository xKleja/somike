using System;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Somike.Engine;
using Somike.Services;

namespace Somike;

public partial class App : Application
{
    public static new App Current => (App)Application.Current;
    public EngineClient Engine { get; private set; } = null!;
    public LaunchOptions Options { get; private set; } = new();
    public AppPreferences Preferences { get; private set; } = new();
    public MainWindow Window { get; private set; } = null!;

    public App()
    {
        UnhandledException += (_, e) => CrashLog.Write(e.Exception, e.Message);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject as Exception, "Unhandled");
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        Options = LaunchOptions.Parse(Environment.GetCommandLineArgs().Skip(1).ToArray());
        Preferences = AppPreferences.Load(Options.Demo is null ? System.IO.Path.Combine(CrashLog.Folder, "ui.json") : null);
        IEngine engine = Options.Demo is { } scenario ? new DemoEngine(scenario) : new NativeEngine();
        Engine = new EngineClient(engine, DispatcherQueue.GetForCurrentThread());
        Window = new MainWindow();
        Engine.Send("ready", new { hwnd = (long)WinRT.Interop.WindowNative.GetWindowHandle(Window) });
        if (Options.Screenshot is { } file) { await Window.CaptureAsync(file); Engine.Dispose(); Exit(); return; }
        if (Options.Live) Engine.Send("setLive", new { value = true });
        if (!Options.Tray) Window.Activate();
    }
}
