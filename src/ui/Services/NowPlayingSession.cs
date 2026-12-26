using System;
using System.Linq;

namespace Somike.Services;

/// <summary>Which app a Windows media session belongs to. Windows only gives an "app user model id". No Windows calls here.</summary>
public static class NowPlayingSession
{
    // Ids that do not contain the name of the executable, or belong to a Store app.
    private static readonly (string Executable, string Name, string[] Ids)[] Known =
    [
        ("spotify.exe", "Spotify", ["SpotifyAB.SpotifyMusic"]),
        ("chrome.exe", "Google Chrome", ["Chrome"]),
        ("msedge.exe", "Microsoft Edge", ["MSEdge", "Microsoft.MicrosoftEdge"]),
        ("firefox.exe", "Firefox", ["Mozilla.Firefox", "Firefox"]),
        ("brave.exe", "Brave", ["Brave"]),
        ("opera.exe", "Opera", ["OperaSoftware", "Opera"]),
        ("vivaldi.exe", "Vivaldi", ["Vivaldi"]),
        ("microsoft.media.player.exe", "Media Player", ["Microsoft.ZuneMusic"]),
        ("applemusic.exe", "Apple Music", ["AppleInc.AppleMusicWin"]),
        ("vlc.exe", "VLC", ["VideoLAN.VLC"]),
    ];
    private static readonly string[] Browsers = ["chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe"];

    /// <summary>The executable behind a session id, in lower case: "SpotifyAB.SpotifyMusic_zpd!Spotify" is spotify.exe. "" if unknown.</summary>
    public static string Executable(string id)
    {
        if (id.Length == 0) return "";
        var file = id[(id.LastIndexOf('\\') + 1)..];
        if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return file.ToLowerInvariant();
        // Firefox uses a hash of its folder: sixteen hexadecimal digits.
        if (id.Length == 16 && id.All(char.IsAsciiHexDigit)) return "firefox.exe";
        foreach (var (executable, _, ids) in Known)
            if (ids.Any(known => StartsWithWord(id, known))) return executable;
        return "";
    }

    public static bool Belongs(string id, string executable) =>
        executable.Length > 0 && Executable(id).Equals(executable, StringComparison.OrdinalIgnoreCase);

    public static bool IsBrowser(string id) => Browsers.Contains(Executable(id));

    /// <summary>A name to show. "SomeCorp.CoolPlayer_hash!App" is CoolPlayer; ids that say nothing are "Another app".</summary>
    public static string DisplayName(string id)
    {
        var executable = Executable(id);
        if (executable.Length == 0)
        {
            var end = id.IndexOf('_');
            var package = end > 0 && id.Contains('!') ? id[(id.LastIndexOf('.', end) + 1)..end] : "";
            return package.Length > 0 && package.All(char.IsLetter) ? package : "Another app";
        }
        if (Known.FirstOrDefault(k => k.Executable == executable).Name is { } name) return name;
        var stem = executable[..^4];
        return stem.Length == 0 ? "Another app" : char.ToUpperInvariant(stem[0]) + stem[1..];
    }

    // "Chrome", "Chrome.Profile1" and "Brave._crx_x", but not "ChromeTools".
    private static bool StartsWithWord(string id, string word) =>
        id.StartsWith(word, StringComparison.OrdinalIgnoreCase) && (id.Length == word.Length || !char.IsLetterOrDigit(id[word.Length]));
}
