using System.Linq;
using Somike.Engine;
using Somike.Services;

namespace Somike.Pages;

/// <summary>What Home shows of the engine state. The words come from <see cref="StatusText"/>.</summary>
public sealed record HomeView
{
    public bool Ready { get; init; }
    public bool Setup { get; init; }
    public AudioApp? App { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    /// <summary>The detail is a warning: people in a call would hear themselves.</summary>
    public bool Caution { get; init; }
    public bool On { get; init; }
    public bool Live { get; init; }
    public bool CanSwitch { get; init; }
    public double Gain { get; init; } = 1;
    public bool SendVoice { get; init; }

    public static HomeView From(EngineState s)
    {
        var app = s.Sources.FirstOrDefault(a => a.Id == s.SourceId);
        // "Not running" does not keep anyone from starting: it may be another app that uses the microphone alone.
        var blocked = s.Injector.EnhancementsOff;
        return new()
        {
            Ready = s.Sources.Count > 0 || s.View == "setup",
            Setup = s.View == "setup",
            App = app,
            Title = StatusText.Title(s),
            Detail = StatusText.Detail(s),
            Caution = StatusText.Detail(s).EndsWith("will hear themselves.", System.StringComparison.Ordinal),
            On = s.Live.On,
            Live = s.Live.On && s.Live.Phase == "live",
            CanSwitch = s.Live.On || (app is not null && s.Injector.Installed && !blocked && !s.Setup.Busy),
            Gain = s.Gain,
            SendVoice = !s.MuteMic,
        };
    }
}
