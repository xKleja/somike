using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Somike.Services;

/// <summary>
/// Looks up a missing album cover: the song in MusicBrainz, the picture in the Cover Art Archive. Both are free,
/// need no account and are asked at most once per second. Only title, artist and album are sent. Results, also
/// "there is none", are kept in a small folder.
/// </summary>
internal sealed class NowPlayingCovers(string folder)
{
    private const int MaxImageBytes = 2 << 20, MaxSearchBytes = 2 << 20, MaxRedirects = 4;
    private const long MaxFolderBytes = 20 << 20;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10), KeepMisses = TimeSpan.FromDays(14), PauseAfterError = TimeSpan.FromMinutes(5);
    private static readonly HttpClient Http = CreateClient();
    // One lookup at a time in the whole app: the limit is per address, not per card.
    private static readonly SemaphoreSlim Turn = new(1);
    private static DateTimeOffset nextRequest, pausedUntil;

    public static NowPlayingCovers Default { get; } = new(Path.Combine(CrashLog.Folder, "Covers"));

    /// <summary>The picture (JPEG or PNG), or null. Never throws, except when cancelled.</summary>
    public async Task<byte[]?> FindAsync(SongKey song, CancellationToken cancel)
    {
        if (NowPlayingMatch.Query(song) is not { } query) return null;
        var file = Path.Combine(folder, NowPlayingMatch.CacheName(song));
        await Turn.WaitAsync(cancel);
        try
        {
            if (await ReadCacheAsync(file, cancel) is { } known) return known.Length > 0 ? known : null;
            if (DateTimeOffset.UtcNow < pausedUntil) return null;
            var picture = await LookUpAsync(song, query, cancel) ?? [];
            await WriteCacheAsync(file, picture);
            return picture.Length > 0 ? picture : null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or UnauthorizedAccessException or InvalidOperationException
            || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            // Offline or busy servers: not a "no cover" answer, but no reason to keep asking either.
            pausedUntil = DateTimeOffset.UtcNow + PauseAfterError;
            return null;
        }
        finally { Turn.Release(); }
    }

    private static async Task<byte[]?> LookUpAsync(SongKey song, string query, CancellationToken cancel)
    {
        var search = await GetAsync(new($"https://musicbrainz.org/ws/2/recording?fmt=json&limit=50&query={Uri.EscapeDataString(query)}"), MaxSearchBytes, cancel);
        if (search is null) return null;
        using var results = JsonDocument.Parse(search);
        foreach (var group in NowPlayingMatch.ReleaseGroups(song, results.RootElement))
        {
            var picture = await GetAsync(new($"https://coverartarchive.org/release-group/{group}/front-250"), MaxImageBytes, cancel);
            if (picture is not null && NowPlayingMatch.IsImage(picture)) return picture;
        }
        return null;
    }

    /// <summary>The body, or null for "not found". MusicBrainz often answers "busy, try again": waits longer each time.</summary>
    private static async Task<byte[]?> GetAsync(Uri address, int limit, CancellationToken cancel)
    {
        for (var pause = 2; ; pause *= 2)
        {
            try { return await GetOnceAsync(address, limit, cancel); }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.ServiceUnavailable && pause <= 8) { }
            await Task.Delay(TimeSpan.FromSeconds(pause), cancel);
        }
    }

    // Follows redirects itself, to check every address.
    private static async Task<byte[]?> GetOnceAsync(Uri address, int limit, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var wait = nextRequest - DateTimeOffset.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel);
        nextRequest = DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(1100);
        timeout.CancelAfter(Timeout);
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!NowPlayingMatch.IsAllowed(address)) throw new HttpRequestException("Address not allowed");
            using var response = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next) { address = new Uri(address, next); continue; }
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return null;
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > limit) return null;
            using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var body = new MemoryStream();
            var buffer = new byte[16384];
            for (int read; (read = await stream.ReadAsync(buffer, timeout.Token)) > 0;)
            {
                if (body.Length + read > limit) return null;
                body.Write(buffer, 0, read);
            }
            return body.ToArray();
        }
        throw new HttpRequestException("Too many redirects");
    }

    /// <summary>Null: never asked. Empty: asked, there is none.</summary>
    private static async Task<byte[]?> ReadCacheAsync(string file, CancellationToken cancel)
    {
        FileInfo info = new(file);
        if (!info.Exists || info.Length > MaxImageBytes) return null;
        if (info.Length == 0) return DateTime.UtcNow - info.LastWriteTimeUtc < KeepMisses ? [] : null;
        var data = await File.ReadAllBytesAsync(file, cancel);
        if (!NowPlayingMatch.IsImage(data)) return null;
        info.LastWriteTimeUtc = DateTime.UtcNow;  // recently used ones are kept longest
        return data;
    }

    private async Task WriteCacheAsync(string file, byte[] data)
    {
        try
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(file, data);
            var files = new DirectoryInfo(folder).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc).ToArray();
            long total = 0;
            for (var i = 0; i < files.Length; i++)
                if ((total += files[i].Length) > MaxFolderBytes || i >= 2000) files[i].Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }  // works without a cache too
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(5), AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
        };
        var version = typeof(NowPlayingCovers).Assembly.GetName().Version?.ToString(3) ?? "2";
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"Somike/{version} (https://github.com/xKleja/somike)");
        return client;
    }
}
