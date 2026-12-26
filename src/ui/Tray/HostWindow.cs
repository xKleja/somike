using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Somike.Services;

namespace Somike.Tray;

/// <summary>
/// A hidden top-level window: tray callbacks, taskbar and theme broadcasts, session end, and commands from a second
/// Somike.exe arrive here. Its class name is public: posting WM_CLOSE to it quits Somike (the setup program does),
/// and it disappears only after the engine has stopped.
/// </summary>
internal sealed unsafe class HostWindow : IDisposable
{
    private static HostWindow? current;
    private readonly Func<uint, nint, nint, nint?> handler;

    /// <summary>The handler returns null for the default processing.</summary>
    public HostWindow(string className, Func<uint, nint, nint, nint?> handler)
    {
        this.handler = handler;
        current = this;
        fixed (char* name = className)
        {
            var c = new WindowClass { Size = (uint)sizeof(WindowClass), WndProc = &WndProc, ClassName = name, Instance = NativeLibrary.GetMainProgramHandle() };
            Native.RegisterClassEx(c);
        }
        const uint popup = 0x80000000, toolWindow = 0x80;
        // Not a message-only window: those get no broadcasts and FindWindow does not see them.
        Handle = Native.CreateWindowEx(toolWindow, className, "Somike", popup, 0, 0, 0, 0, 0, 0, NativeLibrary.GetMainProgramHandle(), 0);
        if (Handle == 0) throw new InvalidOperationException($"No host window ({Marshal.GetLastWin32Error()}).");
    }

    public nint Handle { get; private set; }

    public void Dispose()
    {
        if (Handle == 0) return;
        Native.DestroyWindow(Handle);
        Handle = 0;
        current = null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint window, uint message, nint w, nint l)
    {
        try
        {
            if (current is { } me && me.handler(message, w, l) is { } result) return result;
        }
        catch (Exception e) { CrashLog.Write(e, $"Window message {message:X}"); }
        return Native.DefWindowProc(window, message, w, l);
    }
}
