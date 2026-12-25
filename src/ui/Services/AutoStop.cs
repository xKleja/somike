using System;
using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Somike.Engine;

namespace Somike.Services;

/// <summary>Stops sending after AppPreferences.AutoStopMinutes, counted from the moment it was turned on.</summary>
public sealed class AutoStop : IDisposable
{
    private readonly EngineClient engine;
    private readonly AppPreferences preferences;
    private readonly DispatcherQueueTimer timer;
    private DateTimeOffset? started;

    public AutoStop(EngineClient engine, AppPreferences preferences, DispatcherQueue dispatcher)
    {
        (this.engine, this.preferences) = (engine, preferences);
        timer = dispatcher.CreateTimer();
        timer.IsRepeating = false;
        timer.Tick += (_, _) => Stop();
        engine.StateChanged += OnState;
        preferences.PropertyChanged += OnPreference;
    }

    /// <summary>When the audio will be turned off; null when it will not.</summary>
    public DateTimeOffset? Due => started is { } at && preferences.AutoStopMinutes > 0 ? at.AddMinutes(preferences.AutoStopMinutes) : null;

    public void Dispose()
    {
        timer.Stop();
        engine.StateChanged -= OnState;
        preferences.PropertyChanged -= OnPreference;
    }

    private void OnState()
    {
        if (engine.State.Live.On == started.HasValue) return;
        started = engine.State.Live.On ? DateTimeOffset.Now : null;
        Schedule();
    }

    private void OnPreference(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppPreferences.AutoStopMinutes)) Schedule();
    }

    private void Schedule()
    {
        timer.Stop();
        if (Due is not { } due) return;
        var left = due - DateTimeOffset.Now;
        timer.Interval = left > TimeSpan.Zero ? left : TimeSpan.FromMilliseconds(1);
        timer.Start();
    }

    private void Stop()
    {
        if (!engine.State.Live.On) return;
        engine.Send("setLive", new { value = false });
        var minutes = preferences.AutoStopMinutes;
        if (!App.Current.IsUiVisible) Notifications.Show("Sending stopped", $"Somike stopped after {minutes} {(minutes == 1 ? "minute" : "minutes")}, as set in Settings.");
    }
}
