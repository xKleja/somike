using System;
using System.Diagnostics;
using System.Threading;
using Somike.Tray;

namespace Somike.Services;

[Flags]
internal enum AppCommand { None = 0, Show = 1, Live = 2 }

/// <summary>
/// One Somike per user session. A second start hands its request to the first one and ends.
/// To quit Somike from outside, post WM_CLOSE to the window class "Somike.MainWindow", or run "Somike.exe --exit",
/// which does that and returns when the process has ended (0, or 1 after 15 seconds).
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(12), ExitPatience = TimeSpan.FromSeconds(15);
    private const nint Accepted = 1;
    private readonly uint commandMessage = Native.RegisterWindowMessage("Somike.Command");
    private readonly Mutex mutex;
    private AppCommand waiting;
    private bool closeWanted;
    private Action<AppCommand>? commandReceived;
    private Func<uint, nint, nint, nint?>? message;

    private SingleInstance(Mutex mutex, string className)
    {
        this.mutex = mutex;
        Window = new HostWindow(className, OnMessage);
        // If this Somike runs as administrator, a normal second start must still reach it.
        _ = Native.ChangeWindowMessageFilterEx(Window.Handle, commandMessage, 1, 0);
    }

    public HostWindow Window { get; }

    /// <summary>Every other message; null means default processing. A WM_CLOSE during the start is kept for it.</summary>
    public Func<uint, nint, nint, nint?>? Message
    {
        get => message;
        set { message = value; if (closeWanted && value is not null) Native.PostMessage(Window.Handle, Native.WM_CLOSE, 0, 0); }
    }

    /// <summary>A command that arrives while Somike is still starting is delivered on subscription.</summary>
    public event Action<AppCommand> CommandReceived
    {
        add { commandReceived += value; if (waiting != AppCommand.None) value(waiting); waiting = AppCommand.None; }
        remove => commandReceived -= value;
    }

    /// <summary>Null: another Somike handled this start, end now with the exit code.</summary>
    public static SingleInstance? Start(LaunchOptions options, out int exitCode)
    {
        exitCode = 0;
        // Demo runs must never talk to the user's real Somike.
        var suffix = options.Demo is null ? "" : ".Demo";
        var className = "Somike.MainWindow" + suffix;
        var mutex = Open(@"Local\Somike.Instance" + suffix);
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < Patience; Thread.Sleep(50))
        {
            if (mutex is not null && Acquire(mutex)) return options.Exit ? null : new SingleInstance(mutex, className);
            // The first Somike may still be starting or already closing: then there is no window yet, or no more.
            var window = Native.FindWindow(className, null);
            if (window == 0) continue;
            if (options.Exit) { exitCode = Close(window) ? 0 : 1; return null; }
            var command = (options.Tray ? AppCommand.None : AppCommand.Show) | (options.Live ? AppCommand.Live : AppCommand.None);
            _ = Native.GetWindowThreadProcessId(window, out var process);
            Native.AllowSetForegroundWindow(process);
            // It answers only while it is running. If it is about to end, wait for that and start in its place.
            Native.SendMessageTimeout(window, Native.RegisterWindowMessage("Somike.Command"), (nint)command, 0, 0, 8000, out var answer);
            if (answer == Accepted) return null;
        }
        exitCode = 1;
        return null;
    }

    public void Dispose()
    {
        Window.Dispose();
        mutex.ReleaseMutex();
        mutex.Dispose();
    }

    private nint? OnMessage(uint id, nint w, nint l)
    {
        if (id == commandMessage)
        {
            if (commandReceived is { } handler) handler((AppCommand)w); else waiting |= (AppCommand)w;
            return Accepted;
        }
        if (message is not null) return message(id, w, l);
        if (id != Native.WM_CLOSE) return null;
        closeWanted = true;
        return 0;
    }

    /// <summary>Null: a Somike that runs as administrator holds it.</summary>
    private static Mutex? Open(string name)
    {
        try { return new Mutex(false, name); }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static bool Acquire(Mutex mutex)
    {
        try { return mutex.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

    private static bool Close(nint window)
    {
        _ = Native.GetWindowThreadProcessId(window, out var id);
        try
        {
            using var process = Process.GetProcessById((int)id);
            Native.PostMessage(window, Native.WM_CLOSE, 0, 0);
            return process.WaitForExit(ExitPatience);
        }
        catch (ArgumentException) { return true; }
    }
}
