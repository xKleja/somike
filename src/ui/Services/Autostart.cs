using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace Somike.Services;

/// <summary>Start with Windows: the Run key of this user, with --tray. No service, no scheduled task.</summary>
public static class Autostart
{
    private const string Name = "Somike";
    // Demo runs keep the setting here and never touch the user's real entry.
    private static bool demo;
    private static bool IsDemo => App.Current?.Options.Demo is not null;

    private static string root = @"Software\Microsoft\Windows\CurrentVersion";

    private static string RunKey => root + @"\Run";
    private static string ApprovedKey => root + @"\Explorer\StartupApproved\Run";
    private static string Command => $"\"{Environment.ProcessPath}\" --tray";

    /// <summary>True when Windows will start this Somike at sign-in.</summary>
    public static bool IsEnabled
    {
        get
        {
            if (IsDemo) return demo;
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(run?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase) && !IsBlockedByUser;
        }
    }

    /// <summary>The user switched Somike off under Startup apps in Task Manager or Windows Settings. Only they can undo that.</summary>
    public static bool IsBlockedByUser
    {
        get
        {
            if (IsDemo) return false;
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            // Task Manager writes an odd first byte for "disabled".
            return approved?.GetValue(Name) is byte[] { Length: > 0 } data && (data[0] & 1) == 1;
        }
    }

    /// <summary>
    /// False when the wish did not take effect: Windows refused, or the user disabled Somike under Startup apps. In the
    /// second case the entry is still written, so that Somike is listed there and can be switched on.
    /// </summary>
    public static bool TrySet(bool enabled)
    {
        if (IsDemo) { demo = enabled; return true; }
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) run.SetValue(Name, Command); else run.DeleteValue(Name, throwOnMissingValue: false);
            return IsEnabled == enabled;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException)
        {
            CrashLog.Write(e, "Start with Windows not changed");
            return false;
        }
    }
}
