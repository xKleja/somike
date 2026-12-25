using System;
using System.Threading.Tasks;

namespace Somike.Services;

/// <summary>What is playing, as the media card shows it.</summary>
internal sealed record NowPlayingTrack
{
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    /// <summary>The player, or "" when it is the app chosen in Somike.</summary>
    public string AppName { get; init; } = "";
    /// <summary>The picture file from the player, if it gives one.</summary>
    public byte[]? Cover { get; init; }
    /// <summary>A song with enough data to look for its cover online; not a video or a web page.</summary>
    public bool IsSong { get; init; }
    public bool IsPlaying { get; init; }
    public bool CanPlayPause { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanNext { get; init; }
    public bool CanSeek { get; init; }
    /// <summary>Zero for live streams and players that do not tell.</summary>
    public TimeSpan Length { get; init; }
    /// <summary>The position at the time <see cref="At"/>.</summary>
    public TimeSpan Position { get; init; }
    public DateTimeOffset At { get; init; }
    public double Rate { get; init; } = 1;

    public SongKey Song => new(Title, Artist, Album, Length);

    /// <summary>Players report the position only now and then. In between it runs on by the clock.</summary>
    public TimeSpan PositionNow
    {
        get
        {
            var position = IsPlaying ? Position + (DateTimeOffset.UtcNow - At) * Rate : Position;
            return position < TimeSpan.Zero ? TimeSpan.Zero : position > Length ? Length : position;
        }
    }
}

/// <summary>Where tracks come from: Windows, or made-up ones for the demo. Use on the UI thread.</summary>
internal interface INowPlayingSource
{
    /// <summary>Null: nothing is open that plays media.</summary>
    NowPlayingTrack? Track { get; }
    event Action? Changed;
    void Start();
    void Stop();
    /// <summary>The app chosen in Somike, for example "spotify.exe". "" for none.</summary>
    void Prefer(string executable);
    Task PlayPauseAsync();
    Task NextAsync();
    Task PreviousAsync();
    Task SeekAsync(TimeSpan position);
}
