using System;
using System.Text.RegularExpressions;

namespace Somike.Pages;

/// <summary>Wording shared by the soundboard and the online search.</summary>
public static partial class SoundText
{
    public const int MaxNameLength = 60;
    public const int MaxQueryLength = 100;

    /// <summary>"0:02"; a sound is never shown as 0:00. Empty when the length is unknown.</summary>
    public static string Length(uint milliseconds)
    {
        if (milliseconds == 0) return "";
        var seconds = Math.Max(1, (int)Math.Round(milliseconds / 1000.0));
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    public static string License(string id) => id switch
    {
        "cc0" => "CC0",
        "pdm" => "Public domain",
        "" or "unknown" => "",
        _ => id.ToUpperInvariant(),
    };

    public static string Source(string id) => id switch
    {
        "freesound" => "Freesound",
        "wikimedia_audio" or "wikimedia" => "Wikimedia Commons",
        "myinstants" => "Myinstants",
        "" => "",
        _ => char.ToUpperInvariant(id[0]) + id[1..].Replace('_', ' '),
    };

    /// <summary>The site of a sound's page, for sounds that were added earlier.</summary>
    public static string SourceOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        ? uri.Host.EndsWith("freesound.org", StringComparison.OrdinalIgnoreCase) ? "Freesound"
        : uri.Host.EndsWith("wikimedia.org", StringComparison.OrdinalIgnoreCase) ? "Wikimedia Commons"
        : uri.Host.EndsWith("myinstants.com", StringComparison.OrdinalIgnoreCase) ? "Myinstants"
        : uri.Host
        : "";

    public static string Join(params ReadOnlySpan<string> parts)
    {
        var result = "";
        foreach (var part in parts) if (part.Length > 0) result += result.Length > 0 ? " · " + part : part;
        return result;
    }

    /// <summary>The engine cleans searches the same way and names the cleaned text in its answer.</summary>
    public static string CleanQuery(string text)
    {
        var clean = Spaces().Replace(text, " ").Trim();
        return clean.Length > MaxQueryLength ? clean[..MaxQueryLength].TrimEnd() : clean;
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
