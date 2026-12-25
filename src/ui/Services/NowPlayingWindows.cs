using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace Somike.Services;

/// <summary>
/// The media session of the app chosen in Somike, otherwise the one Windows itself shows. Listens only between
/// Start and Stop. Windows raises its events on other threads, and any call may fail because the player has just closed.
/// </summary>
internal sealed class NowPlayingWindows(DispatcherQueue queue) : INowPlayingSource
{
    private const int MaxCoverBytes = 8 << 20, MaxText = 300;
    // Between two songs some players report an empty one for a moment.
    private static readonly TimeSpan EmptyGrace = TimeSpan.FromSeconds(2);

    private SessionManager? manager;
    private Session? session;
    private string preferred = "", sessionId = "";
    private bool started;
    private int textVersion;
    private DateTimeOffset emptySince;

    public event Action? Changed;
    public NowPlayingTrack? Track { get; private set; }

    public async void Start()
    {
        if (started) return;
        started = true;
        try { manager ??= await SessionManager.RequestAsync(); }
        catch (Exception e) when (IsGone(e)) { return; }
        if (!started) return;
        manager.SessionsChanged += OnSessionsChanged;
        manager.CurrentSessionChanged += OnCurrentChanged;
        Choose();
    }

    public void Stop()
    {
        if (!started) return;
        started = false;
        if (manager is not null)
        {
            manager.SessionsChanged -= OnSessionsChanged;
            manager.CurrentSessionChanged -= OnCurrentChanged;
        }
        Detach();  // keeps the last track, so the card does not blink when the flyout opens again
    }

    public void Prefer(string executable)
    {
        if (preferred == executable) return;
        preferred = executable;
        if (started && manager is not null) Choose();
    }

    public Task PlayPauseAsync() => Command(s =>
    {
        var info = s.GetPlaybackInfo();
        var playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        if (playing && info.Controls.IsPauseEnabled) return s.TryPauseAsync();
        if (!playing && info.Controls.IsPlayEnabled) return s.TryPlayAsync();
        return s.TryTogglePlayPauseAsync();
    });

    public Task NextAsync() => Command(s => s.TrySkipNextAsync());
    public Task PreviousAsync() => Command(s => s.TrySkipPreviousAsync());
    public Task SeekAsync(TimeSpan position) => Command(s => s.TryChangePlaybackPositionAsync(position.Ticks));

    private async Task Command(Func<Session, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        if (session is not { } target) return;
        try { await command(target); }
        catch (Exception e) when (IsGone(e)) { Choose(); }
    }

    private void OnSessionsChanged(SessionManager sender, SessionsChangedEventArgs args) => queue.TryEnqueue(Choose);
    private void OnCurrentChanged(SessionManager sender, CurrentSessionChangedEventArgs args) => queue.TryEnqueue(Choose);
    private void OnText(Session sender, MediaPropertiesChangedEventArgs args) => queue.TryEnqueue(() => ReadText(sender));
    private void OnPlayback(Session sender, PlaybackInfoChangedEventArgs args) => queue.TryEnqueue(() => ReadPlayback(sender));
    private void OnTimeline(Session sender, TimelinePropertiesChangedEventArgs args) => queue.TryEnqueue(() => ReadPlayback(sender));

    private void Choose()
    {
        if (!started || manager is null) return;
        Session? chosen = null;
        try
        {
            chosen = manager.GetSessions().Where(s => NowPlayingSession.Belongs(s.SourceAppUserModelId, preferred))
                .OrderByDescending(s => s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing).FirstOrDefault()
                ?? manager.GetCurrentSession();
        }
        catch (Exception e) when (IsGone(e)) { }
        Follow(chosen);
    }

    private void Follow(Session? next)
    {
        Detach();
        if (next is null) { sessionId = ""; Update(null); return; }
        try
        {
            var id = next.SourceAppUserModelId;
            next.MediaPropertiesChanged += OnText;
            next.PlaybackInfoChanged += OnPlayback;
            next.TimelinePropertiesChanged += OnTimeline;
            session = next;
            var other = id != sessionId;
            sessionId = id;
            ReadText(next, other);
        }
        catch (Exception e) when (IsGone(e)) { sessionId = ""; Update(null); }
    }

    private void Detach()
    {
        textVersion++;
        if (session is not { } old) return;
        session = null;
        try
        {
            old.MediaPropertiesChanged -= OnText;
            old.PlaybackInfoChanged -= OnPlayback;
            old.TimelinePropertiesChanged -= OnTimeline;
        }
        catch (Exception e) when (IsGone(e)) { }
    }

    private async void ReadText(Session from, bool otherPlayer = false)
    {
        if (!IsCurrent(from)) return;
        var version = ++textVersion;
        try
        {
            var media = await session!.TryGetMediaPropertiesAsync();
            if (media is null) return;
            var cover = await ReadCoverAsync(media.Thumbnail);
            if (version != textVersion || session is null) return;
            var title = Cut(media.Title);
            if (title.Length == 0) { await WaitForTitle(version, otherPlayer); return; }
            emptySince = default;
            var artist = Cut(media.Artist is { Length: > 0 } name ? name : media.AlbumArtist);
            var album = Cut(media.AlbumTitle);
            var kind = media.PlaybackType ?? session.GetPlaybackInfo().PlaybackType;
            Update(WithPlayback(new()
            {
                Title = title,
                Artist = artist,
                Album = album,
                AppName = NowPlayingSession.Belongs(sessionId, preferred) ? "" : NowPlayingSession.DisplayName(sessionId),
                Cover = cover,
                // Web pages name an album only when a music service plays.
                IsSong = kind is null or MediaPlaybackType.Music && artist.Length > 0 && (album.Length > 0 || !NowPlayingSession.IsBrowser(sessionId)),
            }));
        }
        catch (Exception e) when (IsGone(e))
        {
            if (version == textVersion && (otherPlayer || Track is null)) Update(null);
        }
    }

    private async Task WaitForTitle(int version, bool otherPlayer)
    {
        if (otherPlayer || Track is null) { Update(null); return; }
        if (emptySince == default) emptySince = DateTimeOffset.UtcNow;
        await Task.Delay(EmptyGrace);
        if (version == textVersion && emptySince != default) Update(null);
    }

    private void ReadPlayback(Session from)
    {
        if (!IsCurrent(from) || session is null || Track is null) return;
        try { Update(WithPlayback(Track)); }
        catch (Exception e) when (IsGone(e)) { }  // SessionsChanged follows
    }

    private NowPlayingTrack WithPlayback(NowPlayingTrack track)
    {
        var info = session!.GetPlaybackInfo();
        var controls = info.Controls;
        var line = session.GetTimelineProperties();
        var length = line.EndTime - line.StartTime;
        var playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var at = line.LastUpdatedTime.ToUniversalTime();
        return track with
        {
            IsPlaying = playing,
            CanPlayPause = controls.IsPlayPauseToggleEnabled || (playing ? controls.IsPauseEnabled : controls.IsPlayEnabled),
            CanPrevious = controls.IsPreviousEnabled,
            CanNext = controls.IsNextEnabled,
            CanSeek = controls.IsPlaybackPositionEnabled,
            // Longer than a day: a live stream.
            Length = length > TimeSpan.Zero && length < TimeSpan.FromDays(1) ? length : TimeSpan.Zero,
            Position = line.Position - line.StartTime,
            // Players that never set it report the year 1601.
            At = at.Year > 2000 ? at : DateTimeOffset.UtcNow,
            Rate = info.PlaybackRate is > 0 and < 16 ? info.PlaybackRate.Value : 1,
        };
    }

    // Event senders are not always the same object as the session that was subscribed to.
    private bool IsCurrent(Session from)
    {
        try { return started && session is not null && from.SourceAppUserModelId == sessionId; }
        catch (Exception e) when (IsGone(e)) { return false; }
    }

    private void Update(NowPlayingTrack? track)
    {
        // The same picture again keeps its array, so the card does not load it twice.
        if (track?.Cover is { } cover && Track?.Cover is { } old && cover.AsSpan().SequenceEqual(old)) track = track with { Cover = old };
        if (track == Track) return;
        Track = track;
        Changed?.Invoke();
    }

    private static async Task<byte[]?> ReadCoverAsync(IRandomAccessStreamReference? reference)
    {
        if (reference is null) return null;
        try
        {
            using var stream = await reference.OpenReadAsync();
            if (stream.Size is 0 or > MaxCoverBytes) return null;
            using var reader = stream.AsStreamForRead();
            using var copy = new MemoryStream();
            await reader.CopyToAsync(copy);
            return copy.ToArray();
        }
        catch (Exception e) when (IsGone(e)) { return null; }
    }

    private static string Cut(string? text) => text is null ? "" : text.Length <= MaxText ? text.Trim() : text[..MaxText].Trim();

    // A closing player shows up as almost any COM error.
    private static bool IsGone(Exception e) => e is COMException or InvalidOperationException or UnauthorizedAccessException or IOException
        or TaskCanceledException or ObjectDisposedException or ArgumentException or InvalidCastException or NotImplementedException;
}
