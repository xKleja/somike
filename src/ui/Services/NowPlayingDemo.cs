using System;
using System.Threading.Tasks;

namespace Somike.Services;

/// <summary>Made-up tracks for --demo. Scenarios: media, media-paused, media-nocover, media-long. Others play nothing.</summary>
internal sealed class NowPlayingDemo(string scenario) : INowPlayingSource
{
    // A grey checkerboard, 96 x 96.
    private const string Cover = "iVBORw0KGgoAAAANSUhEUgAAAGAAAABgCAAAAADH8yjkAAAATklEQVR42u3YIQ4AMAgDQF7MY/biWUzFkhmSq24421AdckJe+wUAAAAAAACwBPh1KPUBAAAAAAAAtgCmIwAAAAAAAIB/EQAAAAAAAMDIBVQdAQ+ODWXqAAAAAElFTkSuQmCC";

    // The long one plays in the browser, the others in Spotify.
    private readonly string player = scenario == "media-long" ? "Chrome" : "Spotify.exe";

    public event Action? Changed;

    public NowPlayingTrack? Track { get; private set; } = !scenario.StartsWith("media", StringComparison.Ordinal) ? null : new()
    {
        Title = scenario == "media-long" ? "A Song Title That Goes On for Much Longer Than Any Flyout Is Wide (Extended Anniversary Version)" : "Morning Light",
        Artist = scenario == "media-long" ? "The Very Long Band Name Orchestra, Another Artist and Several Guests" : "Example Artist",
        Cover = scenario == "media-nocover" ? null : Convert.FromBase64String(Cover),
        IsPlaying = scenario != "media-paused",
        CanPlayPause = true,
        CanPrevious = scenario != "media-long",
        CanNext = true,
        CanSeek = scenario != "media-nocover",
        Length = TimeSpan.FromSeconds(214),
        Position = TimeSpan.FromSeconds(76),
        At = DateTimeOffset.UtcNow,
    };

    public void Start() => Changed?.Invoke();
    public void Stop() { }
    public void Prefer(string executable)
    {
        var name = NowPlayingSession.Belongs(player, executable) ? "" : NowPlayingSession.DisplayName(player);
        if (Track is not null && Track.AppName != name) Set(Track with { AppName = name });
    }

    public Task PlayPauseAsync() => Set(Track! with { IsPlaying = !Track.IsPlaying, Position = Track.PositionNow, At = DateTimeOffset.UtcNow });
    public Task NextAsync() => Set(Track! with { Position = TimeSpan.Zero, At = DateTimeOffset.UtcNow });
    public Task PreviousAsync() => NextAsync();
    public Task SeekAsync(TimeSpan position) => Set(Track! with { Position = position, At = DateTimeOffset.UtcNow });

    private Task Set(NowPlayingTrack track)
    {
        Track = track;
        Changed?.Invoke();
        return Task.CompletedTask;
    }
}
