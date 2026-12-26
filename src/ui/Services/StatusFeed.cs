using System;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Somike.Engine;

namespace Somike.Services;

/// <summary>The engine state for the pages and the flyout, without flicker (<see cref="StatusCalm"/>). UI thread only.</summary>
internal sealed class StatusFeed
{
    private static StatusFeed? current;
    private readonly EngineClient engine = App.Current.Engine;
    private readonly StatusCalm calm = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly DispatcherQueueTimer again = DispatcherQueue.GetForCurrentThread().CreateTimer();
    private Expected expected;
    private string micOfLast = "";
    private TimeSpan expectedUntil;

    private StatusFeed()
    {
        again.IsRepeating = false;
        again.Tick += (_, _) => Refresh();
        engine.StateChanged += Refresh;
        // Windows Audio has just restarted: what is fine now shows at once, a microphone that is late gets its time.
        engine.SetupFinished += result =>
        {
            LastSetup = result.Action == "install" ? result : null;
            micOfLast = engine.State.MicId;
            Expect(result.Action == "uninstall" ? Expected.Anything : Expected.Improvement);
            Refresh();
        };
        if (HasState) Refresh();
    }

    public static StatusFeed Current => current ??= new();

    public EngineState State { get; private set; } = new();
    /// <summary>How the last setup or repair of this microphone ended; null while one runs and after the microphone changed.</summary>
    public SetupResult? LastSetup { get; private set; }
    public event Action? Changed;

    /// <summary>The next changes are the user's doing, for example another microphone.</summary>
    public void Expect(Expected changes) => (expected, expectedUntil) = (changes, clock.Elapsed + TimeSpan.FromSeconds(1.5));

    // "All system audio" is always there once the engine has spoken.
    private bool HasState => engine.State.Sources.Count > 0 || engine.State.View == "setup";

    private void Refresh()
    {
        if (!HasState) return;
        // A restart of the PC is still due with another microphone.
        if (engine.State.Setup.Busy || (engine.State.MicId != micOfLast && LastSetup is { RestartPc: false })) LastSetup = null;
        State = calm.Update(engine.State, clock.Elapsed, clock.Elapsed < expectedUntil ? expected : Expected.Nothing);
        again.Stop();
        if (calm.Due is { } due)
        {
            again.Interval = TimeSpan.FromMilliseconds(Math.Max((due - clock.Elapsed).TotalMilliseconds, 0) + 10);
            again.Start();
        }
        Changed?.Invoke();
    }
}
