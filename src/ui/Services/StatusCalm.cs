using System;
using System.Collections.Generic;
using System.Linq;
using Somike.Engine;

namespace Somike.Services;

/// <summary>A value that is taken over only after it has stayed the same for a while.</summary>
internal sealed class Settled<T>(T first, Func<T, T, bool>? equal = null)
{
    private readonly Func<T, T, bool> equal = equal ?? EqualityComparer<T>.Default.Equals;
    private T candidate = first;
    private TimeSpan? since;

    public T Value { get; private set; } = first;
    /// <summary>When to ask again although nothing new has arrived; null: not needed.</summary>
    public TimeSpan? Due { get; private set; }

    /// <summary>The time so far does not count.</summary>
    public void Restart() => since = Due = null;

    /// <summary>True when <see cref="Value"/> changed.</summary>
    public bool Update(T next, TimeSpan now, TimeSpan wait)
    {
        if (equal(next, Value)) { since = Due = null; return false; }
        if (since is null || !equal(next, candidate)) (candidate, since) = (next, now);
        Due = since + wait;
        if (now < Due) return false;
        Value = next;
        since = Due = null;
        return true;
    }
}

internal enum Expected { Nothing, Improvement, Anything }

/// <summary>
/// The engine state as the interface shows it. What the user does shows at once. What happens by itself (a problem, a
/// microphone or an app that vanishes, a pause between two songs) shows after it lasted a second and goes after things
/// have been fine for two, so a value that flips quickly changes the screen once at most. No Windows calls here.
/// </summary>
internal sealed class StatusCalm
{
    public static readonly TimeSpan Worse = TimeSpan.FromSeconds(1), Better = TimeSpan.FromSeconds(2.25);

    private sealed record Place(string View, IReadOnlyList<Mic> Mics, string MicId, bool Installed);
    private readonly record struct App(bool Running, bool Active);

    private readonly Settled<bool> enhancementsOff = new(false), needsUpdate = new(false), notRunning = new(false), muted = new(false), micIdle = new(false);
    private readonly Settled<string> effectPack = new("");
    private readonly Dictionary<string, (Settled<bool> Listed, Settled<App> State, AudioApp Last)> apps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Settled<Place> place = new(new("", [], "", false), (a, b) => a.View == b.View && a.MicId == b.MicId && a.Installed == b.Installed && a.Mics.SequenceEqual(b.Mics));
    private readonly Settled<LiveStatus> live = new(new());
    private bool started;
    private string source = "";

    /// <summary>When to call <see cref="Update"/> again with the same state; null: not needed.</summary>
    public TimeSpan? Due { get; private set; }

    /// <param name="raw">The newest state of the engine.</param>
    /// <param name="now">Any clock that only goes forward.</param>
    /// <param name="expected">Which changes the user has just caused; they show at once.</param>
    public EngineState Update(EngineState raw, TimeSpan now, Expected expected = Expected.Nothing)
    {
        if (!started) expected = Expected.Anything;
        TimeSpan After(TimeSpan wait, bool better) => expected == Expected.Anything || (better && expected == Expected.Improvement) ? TimeSpan.Zero : wait;
        Due = null;

        var same = place.Value.View == raw.View && place.Value.MicId == raw.MicId;
        Step(place, new(raw.View, raw.Mics, raw.MicId, raw.Injector.Installed), same ? Worse : Better, better: raw.View == "main");
        var here = place.Value;
        // While the microphone is gone, what the engine says about it means nothing, and the time proves nothing.
        if (raw.View == here.View && raw.MicId == here.MicId)
        {
            Flag(enhancementsOff, raw.Injector.EnhancementsOff);
            Flag(needsUpdate, raw.Injector.NeedsUpdate);
            Flag(notRunning, raw.Injector.NotRunning);
            Flag(micIdle, !raw.Injector.MicInUse);
            Flag(muted, raw.MicMutedInWindows);
            var pack = raw.Injector.EffectPack;
            Step(effectPack, pack, pack.Length > 0 ? Worse : Better, pack.Length == 0);
        }
        else
        {
            foreach (var flag in new[] { enhancementsOff, needsUpdate, notRunning, micIdle, muted }) flag.Restart();
            effectPack.Restart();
        }

        void Flag(Settled<bool> flag, bool bad) => Step(flag, bad, bad ? Worse : Better, !bad);
        void Step<T>(Settled<T> value, T next, TimeSpan wait, bool better)
        {
            value.Update(next, now, After(wait, better));
            Remember(value.Due);
        }

        // Start, Stop and another app are the user's doing; only the rest of the phase happens by itself.
        var acted = expected == Expected.Anything || raw.Live.On != live.Value.On || raw.SourceId != source;
        source = raw.SourceId;
        live.Update(raw.Live, now, acted ? TimeSpan.Zero : raw.Live.Phase == "live" && live.Value.Phase == "error" ? Better : Worse);
        Remember(live.Due);
        var sources = Sources(raw, now, expected == Expected.Anything);
        started = true;
        return raw with
        {
            View = here.View,
            Mics = here.Mics,
            MicId = here.MicId,
            Injector = new(here.Installed, enhancementsOff.Value, needsUpdate.Value, !micIdle.Value, effectPack.Value, notRunning.Value),
            MicMutedInWindows = muted.Value,
            Live = live.Value,
            Sources = sources,
        };
    }

    private IReadOnlyList<AudioApp> Sources(EngineState raw, TimeSpan now, bool atOnce)
    {
        TimeSpan After(TimeSpan wait) => atOnce ? TimeSpan.Zero : wait;
        foreach (var app in raw.Sources)
        {
            var state = new App(app.Running, app.Active);
            // On the first look everything counts; later an app has to stay for a moment.
            if (!apps.TryGetValue(app.Id, out var known)) known = (new(!started || app.Id == raw.SourceId), new(state), app);
            known.Listed.Update(true, now, app.Id == raw.SourceId ? TimeSpan.Zero : After(Worse));
            known.State.Update(state, now, After(state is { Running: true, Active: true } ? Worse : Better));
            Remember(known.Listed.Due);
            Remember(known.State.Due);
            apps[app.Id] = known with { Last = app };
        }
        foreach (var (id, known) in apps.Where(a => raw.Sources.All(s => !s.Id.Equals(a.Key, StringComparison.OrdinalIgnoreCase))).ToArray())
        {
            known.Listed.Update(false, now, After(Better));
            Remember(known.Listed.Due);
            if (!known.Listed.Value) apps.Remove(id);
        }
        // The engine's order, then those it has just dropped, "All system audio" last.
        return raw.Sources.Select(a => a.Id).Concat(apps.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(id => apps.GetValueOrDefault(id)).Where(a => a.Listed?.Value == true)
            .Select(a => a.Last with { Running = a.State.Value.Running, Active = a.State.Value.Active })
            .OrderBy(a => a.System).ToArray();
    }

    private void Remember(TimeSpan? due)
    {
        if (due is not null && (Due is null || due < Due)) Due = due;
    }
}
