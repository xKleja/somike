using System;

namespace Somike.Controls;

/// <summary>
/// Global hotkeys pause while one recorder records. Every start is followed by exactly one stop, whoever
/// asks for it and however often.
/// </summary>
public sealed class HotkeyCapture(Action<bool> send)
{
    private object? owner;
    private Action? interrupted;

    public bool IsActive => owner is not null;

    /// <param name="onInterrupted">Called when another recorder starts before this one ended.</param>
    public void Begin(object recorder, Action onInterrupted)
    {
        if (ReferenceEquals(owner, recorder)) return;
        var previous = interrupted;
        var wasActive = IsActive;
        owner = recorder;
        interrupted = onInterrupted;
        previous?.Invoke();
        if (!wasActive) send(true);
    }

    public void End(object recorder)
    {
        if (!ReferenceEquals(owner, recorder)) return;
        owner = null;
        interrupted = null;
        send(false);
    }
}
