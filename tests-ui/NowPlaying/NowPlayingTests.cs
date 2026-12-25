using System;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Somike.Services;

namespace Somike.Tests;

[TestClass]
public class NowPlayingTests
{
    [TestMethod]
    public void SessionsBelongToApps()
    {
        foreach (var (id, exe) in new[]
        {
            ("Spotify.exe", "spotify.exe"),
            ("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "spotify.exe"),
            (@"C:\Users\x\AppData\Roaming\Spotify\Spotify.exe", "spotify.exe"),
            ("Chrome", "chrome.exe"),
            ("Chrome.UserData.Profile1", "chrome.exe"),
            ("ChromeTools", ""),
            ("MSEdge", "msedge.exe"),
            ("308046B0AF4A39CB", "firefox.exe"),
            ("firefox.exe", "firefox.exe"),
            ("Mozilla.Firefox_n80bbvh6b1yt2!App", "firefox.exe"),
            ("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "microsoft.media.player.exe"),
            ("foobar2000.exe", "foobar2000.exe"),
            ("", ""),
            (".exe", ".exe")
        })
            Is(NowPlayingSession.Executable(id), exe, id);
        Is(NowPlayingSession.DisplayName("foobar2000.exe"), "Foobar2000", "name");
        Is(NowPlayingSession.DisplayName(".exe"), "Another app", "name");
        Is(NowPlayingSession.DisplayName("{6D809377}"), "Another app", "name");
        Is(NowPlayingSession.DisplayName("SomeCorp.CoolPlayer_8wekyb3d8bbwe!App"), "CoolPlayer", "name");
        Is(NowPlayingSession.Belongs("Chrome", ""), false, "none");
        Is(NowPlayingSession.Belongs("", ""), false, "none");
    }

    [TestMethod]
    public void CoversMatchOnlyTheSameSong()
    {
        foreach (var (a, b, same) in new[]
        {
            ("Clair de Lune", "Clair de lune", true),
            ("Song (feat. X)", "Song", true),
            ("Song - Remastered 2011", "Song", true),
            ("Song (2009 Remaster)", "Song", true),
            ("Song (Live)", "Song", false),
            ("Song - Live at Wembley", "Song (live)", true),
            ("Live and Let Die", "Live and Let Die", true),
            ("Song (Acoustic)", "Song (Remix)", false),
            ("Beyoncé", "Beyonce", true),
            ("夜に駆ける", "夜に駆ける", true),
            ("Don’t Stop", "Don't Stop", true),
            ("Song 2", "Song", false),
            ("(What's the Story) Morning Glory?", "What's the Story Morning Glory", true),
            ("", "", false)
        })
            Is(NowPlayingMatch.SameTitle(a, b), same, $"{a} / {b}");
        Is(NowPlayingMatch.Query(new("Say \"Hi\" (Official Video)", "A & B")), "recording:\"Say \\\"Hi\\\"\" AND artist:\"A\"", "query");
        Is(NowPlayingMatch.Query(new("Song", "")), null, "no artist");
        string Rec(string title, string artist, int len, string releases, string dis = "") => $$"""{"title":"{{title}}","length":{{len}},"disambiguation":"{{dis}}","artist-credit":[{"name":"{{artist}}"}],"releases":[{{releases}}]}""";
        string Rel(string title, string g, string type = "Album", string date = "2000", string extra = "", string sec = "") => $$"""{"title":"{{title}}","status":"Official","date":"{{date}}"{{extra}},"release-group":{"id":"{{g}}","title":"{{title}}","primary-type":"{{type}}"{{(sec == "" ? "" : ",\"secondary-types\":[\"" + sec + "\"]")}} } }""";
        const string G1 = "11111111-1111-1111-1111-111111111111", G2 = "22222222-2222-2222-2222-222222222222";
        string Run(SongKey s, params string[] recs) { using var d = JsonDocument.Parse($"{{\"recordings\":[{string.Join(',', recs)}]}}"); return string.Join(",", NowPlayingMatch.ReleaseGroups(s, d.RootElement).Select(x => x[..1])); }
        var len = TimeSpan.FromSeconds(200);
        Is(Run(new("Song", "Band", "", len), Rec("Song", "Band", 201000, Rel("Single", G1, "Single", "1999") + "," + Rel("Album", G2))), "2,1", "album first");
        Is(Run(new("Song", "Band", "", len), Rec("Song", "Band", 260000, Rel("Album", G2))), "", "other length");
        Is(Run(new("Song", "Band"), Rec("Song", "Band", 200000, Rel("Album", G2))), "", "no length, no album");
        Is(Run(new("Song", "Band", "Album (Deluxe Edition)"), Rec("Song", "Band", 200000, Rel("Album", G2) + "," + Rel("Other", G1))), "2", "album decides");
        Is(Run(new("Song", "Band", "Album"), Rec("Song", "Other Band", 200000, Rel("Album", G2))), "", "other artist");
        Is(Run(new("Song", "Band", "", len), Rec("Song", "Band", 200000, Rel("Hits", G1, sec: "Compilation"))), "", "compilation");
        Is(Run(new("Song", "Band", "", len), Rec("Song", "Band", 200000, Rel("Mix", G1, extra: ",\"artist-credit\":[{\"name\":\"DJ\"}]"))), "", "someone else's release");
        Is(Run(new("Song", "Band", "", len), Rec("Song", "Band", 200000, Rel("Album", G2), "live, 1999")), "", "live recording");
        Is(Run(new("Song", "Tyler, The Creator", "", len), Rec("Song", "Tyler, The Creator", 200000, Rel("Album", G2))), "2", "comma in the name");
        Is(Run(new("Song", "Band", "", len), Rec("Song", "Band", 200000, Rel("Album", "not-a-guid"))), "", "bad id");
        using (var odd = JsonDocument.Parse("""{"recordings":[{"title":"Song","length":null,"artist-credit":[{"name":"Band"}],"releases":[{"release-group":null},5]},7,null]}""")) Is(NowPlayingMatch.ReleaseGroups(new("Song", "Band", "Album"), odd.RootElement).Count, 0, "odd json");
        using (var odd = JsonDocument.Parse("[]")) Is(NowPlayingMatch.ReleaseGroups(new("Song", "Band"), odd.RootElement).Count, 0, "array");
        foreach (var (u, ok) in new[]
        {
            ("https://archive.org/x", true),
            ("https://dn1.ca.archive.org/x", true),
            ("http://archive.org/x", false),
            ("https://evilarchive.org/x", false),
            ("https://archive.org.evil.com/x", false),
            ("https://archive.org:8443/x", false),
            ("https://a@archive.org/x", false),
            ("https://127.0.0.1/", false)
        })
            Is(NowPlayingMatch.IsAllowed(new(u)), ok, u);
        Is(NowPlayingMatch.CacheName(new("Sóng", "Band")), NowPlayingMatch.CacheName(new("song", "band", "", len)), "cache name");
        Is(NowPlayingMatch.IsImage("GIF89a"u8), false, "gif");
    }

    private static void Is(object? got, object? want, string what) => Assert.AreEqual(want, got, what);
}
