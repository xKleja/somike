using System;
using System.Threading;

namespace Somike.Services;

/// <summary>
/// Catches what async void methods throw on the UI thread. Without it such an exception goes straight to the
/// Windows App SDK, which ends the process with 0xC000027B before UnhandledException is raised.
/// </summary>
internal sealed class GuardedContext(SynchronizationContext inner, Action<Exception> failed) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => inner.Post(s =>
    {
        try { d(s); }
        catch (Exception e) { failed(e); }
    }, state);

    public override void Send(SendOrPostCallback d, object? state) => inner.Send(d, state);
    public override SynchronizationContext CreateCopy() => this;
}
