using System;

namespace Somike.Engine;

/// <summary>Raw transport: JSON in, JSON out. Received may be raised on any thread.</summary>
public interface IEngine : IDisposable
{
    event Action<string>? Received;
    void Post(string json);
}
