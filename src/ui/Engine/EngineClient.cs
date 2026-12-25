using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Dispatching;

namespace Somike.Engine;

/// <summary>
/// The latest engine state plus typed events, all on the UI thread. Pages read the properties when they
/// open and subscribe while they are loaded.
/// </summary>
public sealed class EngineClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IEngine engine;
    private readonly DispatcherQueue dispatcher;
    private readonly Dictionary<string, string> icons = new(StringComparer.OrdinalIgnoreCase);

    public EngineClient(IEngine engine, DispatcherQueue dispatcher)
    {
        this.engine = engine;
        this.dispatcher = dispatcher;
        engine.Received += OnReceived;
    }

    public EngineState State { get; private set; } = new();
    public EngineSettings Settings { get; private set; } = new();
    public VoiceState Voice { get; private set; } = new(new VoiceSettings());
    public SoundLibrary Library { get; private set; } = new();
    public PlayingState Playing { get; private set; } = new();
    /// <summary>App icons as PNG data URLs, by <see cref="AudioApp.IconKey"/>.</summary>
    public IReadOnlyDictionary<string, string> Icons => icons;

    public event Action? StateChanged;
    public event Action? SettingsChanged;
    public event Action? VoiceChanged;
    public event Action? LibraryChanged;
    public event Action? PlayingChanged;
    public event Action? IconsChanged;
    public event Action<double>? Level;
    public event Action<VoiceMeter>? Meter;
    public event Action<Preflight>? PreflightReceived;
    public event Action<SetupResult>? SetupFinished;
    public event Action<SearchResults>? SearchCompleted;
    public event Action<string, string>? OnlineStateChanged;
    /// <summary>text, isError</summary>
    public event Action<string, bool>? Toast;

    /// <summary>Send("setGain", new { value = 1.2 })</summary>
    public void Send(string cmd, object? fields = null)
    {
        var message = fields is null ? new JsonObject() : JsonSerializer.SerializeToNode(fields, Json)!.AsObject();
        message["cmd"] = cmd;
        engine.Post(message.ToJsonString(Json));
    }

    public void Dispose()
    {
        engine.Received -= OnReceived;
        engine.Dispose();
    }

    private void OnReceived(string json) => dispatcher.TryEnqueue(() => Handle(json));

    private void Handle(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var m = document.RootElement;
            switch (m.GetProperty("type").GetString())
            {
                case "state": State = Read<EngineState>(m, "state"); StateChanged?.Invoke(); break;
                case "level": Level?.Invoke(m.GetProperty("value").GetDouble()); break;
                case "icons":
                    foreach (var (key, value) in Read<Dictionary<string, string>>(m, "icons")) icons[key] = value;
                    IconsChanged?.Invoke();
                    break;
                case "toast": Toast?.Invoke(m.GetProperty("text").GetString() ?? "", m.GetProperty("tone").GetString() == "err"); break;
                case "app.settings": Settings = Read<EngineSettings>(m, "settings"); SettingsChanged?.Invoke(); break;
                case "setup.preflight": PreflightReceived?.Invoke(m.Deserialize<Preflight>(Json)!); break;
                case "setup.result": SetupFinished?.Invoke(m.Deserialize<SetupResult>(Json)!); break;
                case "mic.state": Voice = m.Deserialize<VoiceState>(Json)!; VoiceChanged?.Invoke(); break;
                case "mic.meter": Meter?.Invoke(m.Deserialize<VoiceMeter>(Json)!); break;
                case "sb.library": Library = Read<SoundLibrary>(m, "library"); LibraryChanged?.Invoke(); break;
                case "sb.playing": Playing = m.Deserialize<PlayingState>(Json)!; PlayingChanged?.Invoke(); break;
                case "sb.results": SearchCompleted?.Invoke(m.Deserialize<SearchResults>(Json)!); break;
                case "sb.online": OnlineStateChanged?.Invoke(m.GetProperty("id").GetString() ?? "", m.GetProperty("state").GetString() ?? "idle"); break;
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            System.Diagnostics.Debug.WriteLine($"Engine message ignored: {e.Message}");
        }
    }

    private static T Read<T>(JsonElement message, string name) => message.GetProperty(name).Deserialize<T>(Json)!;
}
