using System;
using System.Threading.Tasks;

namespace Somike.Services;

/// <summary>Made-up tracks for --demo. Scenarios: media, media-paused, media-nocover, media-long. Others play nothing.
/// flapping: the player vanishes and returns every second.</summary>
internal sealed class NowPlayingDemo(string scenario) : INowPlayingSource
{
    // A grey checkerboard, 96 x 96.
    private const string Cover = "iVBORw0KGgoAAAANSUhEUgAAAGAAAABgCAAAAADH8yjkAAAATklEQVR42u3YIQ4AMAgDQF7MY/biWUzFkhmSq24421AdckJe+wUAAAAAAACwBPh1KPUBAAAAAAAAtgCmIwAAAAAAAIB/EQAAAAAAAMDIBVQdAQ+ODWXqAAAAAElFTkSuQmCC";

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? flap;

    public event Action? Changed;

    public NowPlayingTrack? Track { get; private set; } = !scenario.StartsWith("media", StringComparison.Ordinal) && scenario is not ("flapping" or "flapping-media") ? null : new()
    {
        Title = scenario == "media-long" ? "A Song Title That Goes On for Much Longer Than Any Flyout Is Wide (Extended Anniversary Version)" : "Morning Light",
        Artist = scenario == "media-long" ? "The Very Long Band Name Orchestra, Another Artist and Several Guests" : "Example Artist",
        AppName = NowPlayingSession.DisplayName(scenario == "media-long" ? "Chrome" : "Spotify.exe"),
        Executable = NowPlayingSession.Executable(scenario == "media-long" ? "Chrome" : "Spotify.exe"),
        Cover = scenario == "media-nocover" ? null : Convert.FromBase64String(Cover),
        IsPlaying = scenario != "media-paused",
        CanPlayPause = true,
        CanPrevious = scenario != "media-long",
        CanNext = true,
        Length = TimeSpan.FromSeconds(214),
    };

    public void Start()
    {
        Changed?.Invoke();
        if (flap is not null || !scenario.StartsWith("flapping", StringComparison.Ordinal)) return;
        var track = Track;
        flap = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        flap.Interval = TimeSpan.FromSeconds(1);
        flap.Tick += (_, _) => { Track = Track is null ? track : null; Changed?.Invoke(); };
        flap.Start();
    }

    public void Stop() { flap?.Stop(); flap = null; }
    public void Prefer(string executable) { }

    public Task PlayPauseAsync() => Set(Track! with { IsPlaying = !Track.IsPlaying });
    public Task NextAsync() => Task.CompletedTask;
    public Task PreviousAsync() => Task.CompletedTask;

    private Task Set(NowPlayingTrack track)
    {
        Track = track;
        Changed?.Invoke();
        return Task.CompletedTask;
    }
}
