using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace Somike.Engine;

/// <summary>
/// Fake engine for UI work and screenshots (--demo). Never touches audio, the registry or the network.
/// Scenarios: main, live, waiting, error, setup, busy, effectpack, nomic, empty, playing, loading (no
/// library yet), many (500 sounds), hotkeytaken, update and offline (update check).
/// Online searches: "zzz" finds nothing, "offline" fails, "slow" never ends.
/// </summary>
public sealed class DemoEngine : IEngine
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Timer timer;
    private readonly object gate = new();
    private EngineState state;
    private EngineSettings settings = new(new Hotkey(0x4D, 3, "Ctrl+Alt+M"));
    private VoiceState voice = new(new VoiceSettings());
    private SoundLibrary library;
    private PlayingState playing = new();
    private bool ready, visible, micVisible;
    private readonly bool libraryPending;
    private OnlineSound[] found = [];
    private double t;

    public event Action<string>? Received;

    public DemoEngine(string scenario = "main")
    {
        var installed = scenario is not ("setup" or "busy" or "nomic");
        var mics = scenario == "nomic" ? [] : new[]
        {
            new Mic("mic-1", "Microphone (fifine Microphone)", true),
            new Mic("mic-2", "Headset Microphone (Astro A50 Voice)"),
        };
        state = new EngineState
        {
            View = installed ? "main" : "setup",
            Setup = scenario == "busy" ? new(true, "Allow the Windows prompt. Sound pauses for a moment.") : new(),
            Mics = mics,
            MicId = mics.FirstOrDefault()?.Id ?? "",
            Injector = new(installed, EffectPack: scenario == "effectpack" ? "Voice Clarity" : ""),
            Sources =
            [
                new("spotify.exe", "Spotify", "spotify.exe", true, true),
                new("chrome.exe", "Google Chrome", "chrome.exe", true, true),
                new("cod.exe", "Call of Duty", "cod.exe", true),
                new("discord.exe", "Discord", "discord.exe", true, VoiceChat: true),
                new("system", "All system audio", Running: true, Active: true, System: true),
            ],
            SourceId = "spotify.exe",
            Live = scenario switch
            {
                "live" or "playing" => new(true, "live"),
                "waiting" => new(true, "waiting"),
                "error" => new(true, "error", "Audio changed, reconnecting"),
                _ => new(),
            },
        };
        string[] names = ["Air horn", "Applause", "Crickets", "Drum roll", "Rimshot", "Sad trombone", "Victory fanfare", "A very long sound name that has to be trimmed somewhere"];
        library = new SoundLibrary
        {
            Ready = installed,
            Settings = new(StopHotkey: new Hotkey(0x60, 0, "Num 0")),
            Sounds = scenario == "empty" ? [] : names.Select((n, i) => new Sound
            {
                Id = $"s{i}", Name = n, DurationMs = (uint)(900 + i * 1450), Broken = i == 4,
                Hotkey = i < 3 ? new Hotkey((uint)(0x61 + i), 0, $"Num {i + 1}") : new(),
                Credit = i == 0 ? new("Air horn, short", "demo_user", "cc0", "https://freesound.org/people/demo/sounds/1/") : null,
            }).ToArray(),
        };
        if (scenario == "playing") playing = new() { Playing = [new("s1", 900, 2350)], Loading = ["s3"] };
        if (scenario == "many") library = library with { Sounds = Enumerable.Range(0, 500).Select(i => new Sound { Id = $"m{i}", Name = $"{names[i % 7]} {i + 1}", DurationMs = (uint)(600 + i * 317 % 90000) }).ToArray() };
        if (scenario == "hotkeytaken")
        {
            settings = settings with { LiveHotkeyFailed = true };
            library = library with { Settings = library.Settings with { StopHotkeyFailed = true }, Sounds = library.Sounds.Select(s => s.Id == "s1" ? s with { HotkeyFailed = true } : s).ToArray() };
        }
        libraryPending = scenario == "loading";
        timer = new Timer(_ => Tick(), null, 50, 50);
    }

    public void Post(string json)
    {
        lock (gate)
        {
            var m = JsonNode.Parse(json)!.AsObject();
            string S(string key) => (string?)m[key] ?? "";
            bool B(string key) => (bool?)m[key] ?? false;
            double N(string key) => (double?)m[key] ?? 0;
            void Edit(Func<Sound, Sound> f) => library = library with { Sounds = library.Sounds.Select(s => s.Id == S("id") ? f(s) : s).ToArray() };
            switch (S("cmd"))
            {
                case "ready": ready = true; break;
                case "ui.visible": visible = B("value"); return;
                case "mic.visible": micVisible = B("value"); voice = voice with { Test = micVisible ? "running" : "off" }; break;
                case "selectSource": state = state with { SourceId = S("id") }; break;
                case "selectMic": state = state with { MicId = S("id") }; break;
                case "setLive": state = state with { Live = B("value") ? new(true, "live") : new() }; break;
                case "toggleLive": state = state with { Live = state.Live.On ? new() : new(true, "live") }; break;
                case "setGain": state = state with { Gain = N("value") }; break;
                case "setMuteMic": state = state with { MuteMic = B("value") }; break;
                case "setup.check": Emit(new { type = "setup.preflight", usingMic = new[] { "Call of Duty" }, playing = new[] { "Spotify" }, effectPack = "Voice Clarity", enhancementsOff = true, driverEffect = false }); return;
                case "setup": state = state with { View = "main", Injector = new(true) }; library = library with { Ready = true }; Emit(new { type = "setup.result", action = "install", outcome = "ok", message = "" }); break;
                case "uninstall": state = state with { View = "setup", Injector = new(), Live = new() }; Emit(new { type = "setup.result", action = "uninstall", outcome = "ok", message = "" }); break;
                case "app.set":
                    if (m["liveHotkey"] is { } key) settings = settings with { LiveHotkey = key.Deserialize<Hotkey>(Json) };
                    break;
                case "mic.set":
                    var merged = JsonSerializer.SerializeToNode(voice.Settings, Json)!.AsObject();
                    foreach (var (k, v) in m["settings"]!.AsObject()) merged[k] = v?.DeepClone();
                    voice = voice with { Settings = merged.Deserialize<VoiceSettings>(Json)! };
                    break;
                case "mic.recommended": voice = voice with { Settings = voice.Settings with { HighPass = true, NoiseSuppression = true, Compressor = true, Limiter = true } }; break;
                case "mic.reset": voice = voice with { Settings = new() }; break;
                case "mic.monitor": voice = voice with { Monitor = B("value") }; break;
                case "sb.play" or "sb.test": playing = new() { Playing = [new(S("id"), 0, library.Sounds.First(s => s.Id == S("id")).DurationMs)] }; break;
                case "sb.stop" or "sb.stopAll": playing = new(); break;
                case "sb.rename": Edit(s => s with { Name = S("value") }); break;
                case "sb.volume": Edit(s => s with { Volume = N("value") }); break;
                case "sb.look": Edit(s => s with { Emoji = S("emoji"), Color = S("color") }); break;
                case "sb.remove": library = library with { Sounds = library.Sounds.Where(s => s.Id != S("id")).ToArray() }; break;
                case "sb.move":
                    var list = library.Sounds.ToList(); var item = list.FirstOrDefault(s => s.Id == S("id"));
                    if (item is null) return;
                    list.Remove(item); list.Insert(Math.Clamp((int)N("index"), 0, list.Count), item); library = library with { Sounds = list };
                    break;
                case "sb.hotkey":
                    var hotkey = new Hotkey((uint)N("vk"), (uint)N("mods"), S("label"));
                    if (S("id") == "") library = library with { Settings = library.Settings with { StopHotkey = hotkey } }; else Edit(s => s with { Hotkey = hotkey });
                    break;
                case "sb.settings":
                    var b = library.Settings;
                    library = library with { Settings = b with { MicVolume = m.ContainsKey("micVolume") ? N("micVolume") : b.MicVolume, Monitor = m.ContainsKey("monitor") ? B("monitor") : b.Monitor, MonitorVolume = m.ContainsKey("monitorVolume") ? N("monitorVolume") : b.MonitorVolume } };
                    break;
                case "sb.import": Emit(new { type = "toast", text = "Added 1 sound", tone = "info" }); return;
                case "sb.search":
                    var query = S("query");
                    var number = (uint)N("page");
                    if (query == "slow") return;
                    found = query is "zzz" or "offline" ? [] : Enumerable.Range(1, 9).Select(i => i % 3 == 0
                        ? new OnlineSound($"o{number}-{i}", $"{query} {i}", Source: "myinstants", Url: $"https://www.myinstants.com/{query}{number}-{i}/", License: "unknown")
                        : new OnlineSound($"o{number}-{i}", i == 4 ? $"{query} in a large hall with a very long title" : $"{query} {i}", "demo_user", "cc0", "freesound", $"https://freesound.org/{query}{number}-{i}/", (uint)(700 * i))).ToArray();
                    Emit(new { type = "sb.results", query, page = number, pageCount = found.Length > 0 ? 3 : 0, total = found.Length * 3, error = query == "offline" ? "Openverse can't be reached." : "", warning = "", items = found });
                    return;
                case "sb.preview": Emit(new { type = "sb.online", id = S("id"), state = "previewing" }); return;
                case "sb.add":
                    if (found.FirstOrDefault(o => o.Id == S("id")) is not { } o) return;
                    Emit(new { type = "sb.online", id = o.Id, state = "adding" });
                    library = library with { Sounds = [.. library.Sounds, new Sound { Id = "a" + o.Id, Name = o.Title, DurationMs = Math.Max(o.DurationMs, 1500), Credit = new(o.Title, o.Creator, o.License, o.Url) }] };
                    Emit(new { type = "sb.online", id = o.Id, state = "added" });
                    break;
                default: return;
            }
            PushAll();
        }
    }

    public void Dispose() { timer.Dispose(); ready = false; }

    private void PushAll()
    {
        Emit(new { type = "state", state });
        Emit(new { type = "app.settings", settings });
        Emit(new { type = "mic.state", settings = voice.Settings, monitor = voice.Monitor, test = voice.Test });
        if (libraryPending) return;
        Emit(new { type = "sb.library", library });
        Emit(new { type = "sb.playing", playing = playing.Playing, loading = playing.Loading });
    }

    private void Tick()
    {
        lock (gate)
        {
            if (!ready) return;
            t += 0.05;
            var wave = 0.45 + 0.3 * Math.Sin(t * 3.1) + 0.15 * Math.Sin(t * 11);
            if (visible && state.Live.Phase == "live") Emit(new { type = "level", value = wave });
            if (micVisible) Emit(new { type = "mic.meter", live = true, effect = true, effectMissing = false, level = -40 + wave * 30, output = -38 + wave * 28, reduction = wave * 4, speech = 0.9, gateOpen = true, suppressing = voice.Settings.NoiseSuppression });
        }
    }

    private void Emit(object message) { if (ready) Received?.Invoke(JsonSerializer.Serialize(message, Json)); }
}
