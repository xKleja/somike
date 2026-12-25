using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Somike.Services;

/// <summary>Semantic version. Pre-releases sort before their release; build metadata (+abc) is ignored.</summary>
public sealed record ReleaseVersion(int Major, int Minor, int Patch, string PreRelease = "") : IComparable<ReleaseVersion>
{
    public static ReleaseVersion? Parse(string? text)
    {
        if (text is null) return null;
        text = text.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        var build = text.IndexOf('+');
        if (build >= 0) text = text[..build];
        var dash = text.IndexOf('-');
        var pre = dash >= 0 ? text[(dash + 1)..] : "";
        if (dash >= 0 && pre.Length == 0) return null;
        var numbers = (dash >= 0 ? text[..dash] : text).Split('.');
        if (numbers.Length is < 1 or > 4) return null;
        var n = new int[4];
        for (var i = 0; i < numbers.Length; i++)
            if (!int.TryParse(numbers[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n[i])) return null;
        return new(n[0], n[1], n[2], pre);
    }

    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null) return 1;
        var c = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        if (c != 0) return c;
        if (PreRelease == other.PreRelease) return 0;
        if (PreRelease.Length == 0) return 1;
        if (other.PreRelease.Length == 0) return -1;
        return ComparePreRelease(PreRelease.Split('.'), other.PreRelease.Split('.'));
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}{(PreRelease.Length > 0 ? "-" + PreRelease : "")}";

    private static int ComparePreRelease(string[] a, string[] b)
    {
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var aNumber = long.TryParse(a[i], out var x);
            var bNumber = long.TryParse(b[i], out var y);
            var c = (aNumber, bNumber) switch
            {
                (true, true) => x.CompareTo(y),
                (true, false) => -1,  // numbers come before words
                (false, true) => 1,
                _ => Math.Sign(string.CompareOrdinal(a[i], b[i])),
            };
            if (c != 0) return c;
        }
        return a.Length.CompareTo(b.Length);
    }
}

/// <summary>The part of GitHub's "latest release" answer that Somike uses.</summary>
public sealed record ReleaseInfo(ReleaseVersion Version, string PageUrl)
{
    public const string AllReleases = "https://github.com/xKleja/somike/releases";

    /// <returns>null when the answer is not a published release with a version as its tag.</returns>
    public static ReleaseInfo? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Flag(root, "draft") || Text(root, "tag_name") is not { } tag) return null;
            if (ReleaseVersion.Parse(tag) is not { } version) return null;
            // The page is opened in the browser, so it has to be on this project.
            var url = Text(root, "html_url");
            return new(version, url is not null && url.StartsWith(AllReleases + "/", StringComparison.OrdinalIgnoreCase) ? url : AllReleases);
        }
        catch (JsonException) { return null; }
    }

    public bool IsNewerThan(ReleaseVersion installed) => Version.CompareTo(installed) > 0;

    /// <summary>Once a day; a clock that was set back does not block checks.</summary>
    public static bool IsCheckDue(DateTimeOffset last, DateTimeOffset now) => now < last || now - last >= TimeSpan.FromDays(1);

    private static string? Text(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static bool Flag(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
