using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;

namespace Somike.Services;

public enum AppTheme { System, Light, Dark }

/// <summary>Position in physical pixels, size in effective pixels: the size survives a change of display scale.</summary>
public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool Maximized);

/// <summary>
/// Interface preferences, in %LOCALAPPDATA%\Somike\ui.json. Audio settings live in the engine.
/// Changing a property saves at once and raises PropertyChanged (UI thread only).
/// </summary>
public sealed partial class AppPreferences : ObservableObject
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private string? path;

    [ObservableProperty] public partial AppTheme Theme { get; set; } = AppTheme.System;
    [JsonIgnore] public ElementTheme ElementTheme => Theme switch { AppTheme.Light => ElementTheme.Light, AppTheme.Dark => ElementTheme.Dark, _ => ElementTheme.Default };
    /// <summary>Closing the window keeps Somike in the tray.</summary>
    [ObservableProperty] public partial bool CloseToTray { get; set; } = true;
    /// <summary>Off: the window has no taskbar button and is not in Alt+Tab, and minimising it sends it to the tray.</summary>
    [ObservableProperty] public partial bool ShowInTaskbar { get; set; } = true;
    /// <summary>The first close explains where the window went.</summary>
    [ObservableProperty] public partial bool TrayHintShown { get; set; }
    /// <summary>Ask GitHub once a day for a newer release.</summary>
    [ObservableProperty] public partial bool CheckForUpdates { get; set; } = true;
    [ObservableProperty] public partial DateTimeOffset LastUpdateCheck { get; set; }
    /// <summary>Turn the app audio off after this many minutes; 0 = never.</summary>
    [ObservableProperty] public partial int AutoStopMinutes { get; set; }

    /// <summary>Look up missing album covers online while the flyout is open.</summary>
    [ObservableProperty] public partial bool FetchCovers { get; set; } = true;
    /// <summary>Where the main window was; null until it has been closed once.</summary>
    [ObservableProperty] public partial WindowPlacement? Window { get; set; }

    /// <summary>A null path keeps everything in memory (demo mode).</summary>
    public static AppPreferences Load(string? path)
    {
        AppPreferences result = new();
        try
        {
            if (path is not null && File.Exists(path)) result = JsonSerializer.Deserialize<AppPreferences>(File.ReadAllText(path), Json) ?? result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { CrashLog.Write(e, "Preferences reset"); }
        result.path = path;
        result.PropertyChanged += (_, _) => result.Save();
        return result;
    }

    private void Save()
    {
        if (path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, Json));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { CrashLog.Write(e, "Preferences not saved"); }
    }
}
