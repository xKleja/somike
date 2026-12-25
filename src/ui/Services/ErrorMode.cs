using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Somike.Services;

/// <summary>
/// Keeps Windows from putting its own error window on the screen when the process is ended by an error that no handler
/// sees (a fail-fast inside the Windows App SDK). Windows shows that window where error reporting is turned off.
/// </summary>
internal static partial class ErrorMode
{
    private const uint FailCriticalErrors = 1, NoFaultWindow = 2, NoOpenFileWindow = 0x8000;

    /// <summary>Runs when Somike.dll is loaded, before Main and any XAML.</summary>
    [ModuleInitializer]
    internal static void Set()
    {
        // Normal runs keep Windows error reporting, which needs no window; test runs keep quiet altogether.
        var quiet = Environment.GetCommandLineArgs().Any(a => a is "--screenshot" or "--hidden" or "--tray-check");
        _ = SetErrorMode(GetErrorMode() | FailCriticalErrors | (quiet ? NoFaultWindow | NoOpenFileWindow : 0));
    }

    [LibraryImport("kernel32")] private static partial uint GetErrorMode();
    [LibraryImport("kernel32")] private static partial uint SetErrorMode(uint mode);
}
