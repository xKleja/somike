using System;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Somike.Services;

public enum AppTheme { System, Light, Dark }

/// <summary>
/// Interface preferences, in %LOCALAPPDATA%\Somike\ui.json. Audio settings live in the engine.
/// Changing a property saves at once and raises PropertyChanged (UI thread only).
/// </summary>
public sealed partial class AppPreferences : ObservableObject
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private string? path;

    [ObservableProperty] public partial AppTheme Theme { get; set; } = AppTheme.System;
    /// <summary>Closing the window keeps Somike in the tray.</summary>
    [ObservableProperty] public partial bool CloseToTray { get; set; } = true;
    /// <summary>The first close explains where the window went.</summary>
    [ObservableProperty] public partial bool TrayHintShown { get; set; }
    /// <summary>Ask GitHub once a day for a newer release. Off until the user turns it on.</summary>
    [ObservableProperty] public partial bool CheckForUpdates { get; set; }
    [ObservableProperty] public partial DateTimeOffset LastUpdateCheck { get; set; }
    /// <summary>Look up album covers online when a player shares none (tray).</summary>
    [ObservableProperty] public partial bool FetchCovers { get; set; } = true;
    /// <summary>Turn the app audio off after this many minutes; 0 = never.</summary>
    [ObservableProperty] public partial int AutoStopMinutes { get; set; }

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
