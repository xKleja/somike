using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Somike.Services;

/// <summary>What identifies a song. Album may be "", Length zero when unknown.</summary>
public sealed record SongKey(string Title, string Artist, string Album = "", TimeSpan Length = default);

/// <summary>
/// Finds the album of a song in MusicBrainz search results. Strict on purpose: no cover is better than a wrong
/// one. Pure logic, no network and no files.
/// </summary>
public static partial class NowPlayingMatch
{
    private static readonly TimeSpan LengthTolerance = TimeSpan.FromSeconds(5);
    // Another performance of the song, usually on another album.
    private static readonly string[] Versions = ["live", "remix", "mix", "acoustic", "instrumental", "karaoke", "demo", "cover", "unplugged", "orchestral", "sped", "slowed", "nightcore"];

    /// <summary>The search for the MusicBrainz recording index, or null when the song is not identified well enough.</summary>
    public static string? Query(SongKey song)
    {
        var title = Phrase(StripExtras(song.Title));
        var artist = Phrase(Artists(song.Artist).FirstOrDefault() ?? "");
        if (title.Length == 0 || artist.Length == 0) return null;
        var album = Phrase(StripExtras(song.Album));
        return $"recording:\"{title}\" AND artist:\"{artist}\"" + (album.Length > 0 ? $" AND release:\"{album}\"" : "");
    }

    /// <summary>Release group ids whose cover belongs to this song, best first, at most three. Empty when nothing is certain.</summary>
    public static IReadOnlyList<string> ReleaseGroups(SongKey song, JsonElement results)
    {
        var album = Normalize(StripExtras(song.Album));
        List<(string Id, int Rank, string Date)> found = [];
        foreach (var recording in Items(results, "recordings"))
        {
            if (!SameTitle(song.Title, Text(recording, "title")) || !SameArtist(song.Artist, recording)) continue;
            // "live, 1999-07-02: Woodstock" is written next to the title, not in it.
            if (VersionWords(song.Title).Count == 0 && Normalize(Text(recording, "disambiguation")).Split(' ').Any(Versions.Contains)) continue;
            var length = Property(recording, "length") is { ValueKind: JsonValueKind.Number } ms && ms.TryGetInt32(out var value) ? TimeSpan.FromMilliseconds(value) : TimeSpan.Zero;
            var lengthKnown = length > TimeSpan.Zero && song.Length > TimeSpan.Zero;
            if (lengthKnown && (length - song.Length).Duration() > LengthTolerance) continue;
            // Without an album, only the length tells this recording from another of the same name.
            if (album.Length == 0 && !lengthKnown) continue;
            foreach (var release in Items(recording, "releases"))
            {
                if (Property(release, "release-group") is not { } group || !Guid.TryParse(Text(group, "id"), out var id)) continue;
                // Compilations and DJ mixes carry someone else's cover.
                if (Property(release, "artist-credit") is not null && !SameArtist(song.Artist, release)) continue;
                var sameAlbum = album.Length > 0 && (Normalize(StripExtras(Text(release, "title"))) == album || Normalize(StripExtras(Text(group, "title"))) == album);
                if (album.Length > 0 && !sameAlbum) continue;
                if (album.Length == 0 && (Text(release, "status") != "Official" || Items(group, "secondary-types").Any())) continue;
                var rank = Text(group, "primary-type") switch { "Album" => 0, "Single" => 1, "EP" => 2, _ => 3 };
                var date = Text(release, "date") is { Length: > 0 } known ? known : "9999";
                found.Add((id.ToString("D"), rank, date));
            }
        }
        return found.OrderBy(f => f.Rank).ThenBy(f => f.Date, StringComparer.Ordinal).Select(f => f.Id).Distinct().Take(3).ToArray();
    }

    /// <summary>File name of a cached cover: a hash, so the folder does not list what was played.</summary>
    public static string CacheName(SongKey song)
    {
        // The length is left out: players round it differently.
        var text = string.Join('\n', Normalize(song.Title), Normalize(song.Artist), Normalize(song.Album));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
    }

    /// <summary>Only these hosts, only HTTPS. Covers are redirected to archive.org's storage servers.</summary>
    public static bool IsAllowed(Uri address) =>
        address is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo: "" }
        && (address.Host is "musicbrainz.org" or "coverartarchive.org" or "archive.org" || address.Host.EndsWith(".archive.org", StringComparison.Ordinal));

    /// <summary>JPEG or PNG by content. Nothing else reaches the decoder.</summary>
    public static bool IsImage(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) || data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

    public static bool SameTitle(string played, string found)
    {
        var a = Normalize(StripExtras(played));
        return a.Length > 0 && a == Normalize(StripExtras(found)) && VersionWords(played).SetEquals(VersionWords(found));
    }

    private static bool SameArtist(string played, JsonElement credited)
    {
        var credits = Items(credited, "artist-credit").Select(c => Normalize(Text(c, "name"))).Where(n => n.Length > 0).ToArray();
        if (credits.Length == 0) return false;
        // The first credited artist is the main one. "Tyler, The Creator" must match as a whole, before splitting.
        return Normalize(played) == credits[0] || Normalize(played) == string.Join(' ', credits) || Artists(played).Any(a => Normalize(a) == credits[0]);
    }

    private static IEnumerable<string> Artists(string text) => ArtistSeparators().Split(text).Select(a => a.Trim()).Where(a => a.Length > 0);

    /// <summary>Drops "(feat. X)", "[Official Video]", "(2011 Remaster)", "- Remastered 2009", "(Deluxe Edition)" and versions.</summary>
    private static string StripExtras(string text)
    {
        var stripped = DashExtra().Replace(BracketExtra().Replace(text, " "), " ").Trim();
        return stripped.Length > 0 ? stripped : text;
    }

    private static HashSet<string> VersionWords(string text)
    {
        // Only in brackets or after a dash: "Live and Let Die" is a title.
        var extras = string.Join(' ', BracketExtra().Matches(text).Select(m => m.Value).Concat(DashExtra().Matches(text).Select(m => m.Value)));
        return Normalize(extras).Split(' ').Where(Versions.Contains).ToHashSet();
    }

    /// <summary>Lower case letters and digits of any script, without accents, single spaces.</summary>
    public static string Normalize(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.Replace("&", " and ").Normalize(NormalizationForm.FormKD))
        {
            if (char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '\u2019') continue;
            if (char.IsLetterOrDigit(c) || char.IsSurrogate(c)) result.Append(char.ToLowerInvariant(c));
            else if (result.Length > 0 && result[^1] != ' ') result.Append(' ');
        }
        return result.ToString().TrimEnd();
    }

    // Inside a quoted Lucene phrase only these two are special.
    private static string Phrase(string text)
    {
        var clean = new string(text.Where(c => !char.IsControl(c)).Take(200).ToArray()).Trim();
        return clean.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    // The answer comes from the network: any part of it may be missing or of another type.
    private static JsonElement? Property(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) ? value : null;

    private static string Text(JsonElement e, string name) =>
        Property(e, name) is { ValueKind: JsonValueKind.String } value ? value.GetString()! : "";

    private static IEnumerable<JsonElement> Items(JsonElement e, string name) =>
        Property(e, name) is { ValueKind: JsonValueKind.Array } value ? value.EnumerateArray() : [];

    [GeneratedRegex(@"\s*(?:,|;|/|&|\+|\band\b|\bx\b|\bfeat\b\.?|\bft\b\.?|\bfeaturing\b|\bwith\b|\bvs\b\.?)\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArtistSeparators();
    [GeneratedRegex(@"[\(\[][^\)\]]*\b(?:feat|ft|featuring|with|official|video|audio|lyrics?|visuali[sz]er|remaster(?:ed)?|deluxe|expanded|anniversary|edition|version|explicit|bonus|mono|stereo|live|remix|mix|acoustic|instrumental|karaoke|demo|cover|unplugged|orchestral|sped|slowed|nightcore|edit)\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BracketExtra();
    [GeneratedRegex(@"\s[-\u2013\u2014]\s[^-\u2013\u2014]*\b(?:remaster(?:ed)?|version|edit|mono|stereo|live|remix|mix|acoustic|instrumental|karaoke|demo|unplugged|deluxe|single|ep)\b[^-\u2013\u2014]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DashExtra();
}
