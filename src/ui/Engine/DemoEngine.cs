using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace Somike.Engine;

/// <summary>
/// Fake engine for UI work and screenshots (--demo). Never touches audio, the registry or the network.
/// Scenarios: main, live, waiting, error, setup, busy, effectpack, nomic, empty, playing.
/// Home and setup: voicechat, system, replace, nosource, noapps, longnames, enhancements, update, muted, mutedindevice, restartpc, repairing, repairfailed, notrunning,
/// driver, cancelled, failed, refused. My mic: voice, noaccess, micfailed, effectmissing.
/// flapping: everything that can change by itself does so every 0.3 to 2 s, nothing on screen may move because of it; one cause
/// alone: flapping-mic, -problem, -live, -apps, -setup, -media.
/// Soundboard and settings: loading (no library yet), many (500 sounds), hotkeytaken, update and offline (update check).
/// Online searches: "zzz" finds nothing, "offline" fails, "slow" never ends. Now playing: media, media-paused, media-nocover, media-long.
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
            new Mic("mic-1", "Microphone (fifine Microphone)", true, installed),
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
                new("vlc.exe", "VLC media player"),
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
        Configure(scenario);
        if (scenario.StartsWith("flapping", StringComparison.Ordinal)) flapping = scenario["flapping".Length..].TrimStart('-');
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
                case "ready": ready = true; Emit(new { type = "icons", icons = Icons }); break;
                case "ui.visible": visible = B("value"); return;
                case "mic.visible": micVisible = B("value"); voice = voice with { Test = micVisible ? micTest : "off", Monitor = false }; break;
                case "selectSource": state = state with { SourceId = S("id") }; break;
                case "forgetSource": state = state with { Sources = state.Sources.Where(a => a.Id != S("id")).ToArray(), SourceId = state.SourceId == S("id") ? "" : state.SourceId }; break;
                case "selectMic": state = state with { MicId = S("id") }; break;
                case "setLive": state = state with { Live = B("value") ? new(true, "live") : new() }; break;
                case "toggleLive": state = state with { Live = state.Live.On ? new() : new(true, "live") }; break;
                case "setGain": state = state with { Gain = N("value") }; break;
                case "setMuteMic": state = state with { MuteMic = B("value") }; break;
                case "setup.check": Emit(new { type = "setup.preflight", usingMic = new[] { "Call of Duty" }, playing = new[] { "Spotify" }, effectPack = "Voice Clarity", enhancementsOff = true, driverEffect = false }); return;
                case "setup": state = state with { View = "main", Injector = new(true) }; library = library with { Ready = true }; Emit(new { type = "setup.result", action = "install", outcome = "ok", message = "" }); break;
                case "uninstall": state = state with { View = "setup", Injector = new(), Live = new(), Mics = state.Mics.Select(x => x with { Installed = false }).ToArray() }; Emit(new { type = "setup.result", action = "uninstall", outcome = "ok", message = "" }); break;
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

    // Plain shapes instead of trademarks. Call of Duty has none: the interface shows its own symbol.
    private static readonly Dictionary<string, string> Icons = new()
    {
        ["spotify.exe"] = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAYAAACqaXHeAAABhklEQVR42u2bPY7DIBBGfQParVach3pvkCu49TV8BVq3Lmk5h69AabFEGkvWCmdNTBJgvuI1URJ7HubHMNN9zz8dZzoIeP1FREAFhoAO2MAScIGVcPSZpe8M9BtRqwAZ6AMm4C9i6L9kDQLurTZlCPqIia5RnACVqbVTngpVggBJfdZ/CH21a1wJ/kaDl/8wju7lrQLGAgL/y/gOAfdpaS4w+I05depMCf6L5mlfOJbuNasAUUnwewkip4C5ouD33SGLgLHC4E8PjGemOl85t2cFyELm+RzrBPmMAN1A8PsVY5IA1VDwGypFgGlQgDkroMXWP3wKYgKmhgVM/wmQDQe/IR8J6BkI6B8JMAwEmCMBgkHwGyImQDESoGICBkYChpgAzUiAjgmwjATYmICFkYAlJsAxEuBiAlZGAlYIQBfAIIhpEAshLIXxMoTXYWyIYEsMm6LYFsfBCI7GcDiK43EkSCBFBklSSJNDoiRSZZEsjXR5FEygZAZFUyibQ+EkSmdRPM2HXxH1sWCOk+FHAAAAAElFTkSuQmCC",
        ["chrome.exe"] = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAYAAACqaXHeAAAB1UlEQVR42u2bO46DMBCGuQHtlj7Llj4BfS5AQUu5Uk5AS0lLS0lLsacgN1hKxE6kiYQiJ+ExdmzyF3+DSOz5jGf8mIm+f/6iT1YEAPYbiUmalJMqUkfqSQNpZA38rON3cv5NHCoARcpILWnaqZb/S4UA4DpqtYDRj1RzG94B0EKjvear0D4AUDxnpzep2js19hh/Yuc1vVkD98UpgMIDw+9VuABwDUuNh8bf1KwNnWuM/+I4PXmujvsqCiAOxPg5hFgSQBOQ8fPpIAKgCND4xY5xSaibAtdpKwDlSZyXWCeoLQCqAxg/XzGuAqAPZPxNeg2A9oAA2qUAjjj6D78CE4D6wADqVwCUg05cSCUpJSWslJ9dHLSvngHILDb8y8a+Wnsk/K6tfmTPANhyfucNW9WzC2d4v+Gx0WC649AltdSn2ARAezLyLr4EbQKQW5jzUoeu0j4hNwGQXvomggASW0vjeSOdcKiTvnOQDJGdCUAv2EBpAUAp2L/eBGDwxPO7iAiDCcDo6fy34QdGAMAUgBNEGMRCCEthbIawHcaBCI7EcCiKY3FcjOBqDJejuB5HggRSZJAkhTQ5JEoiVRbJ0kiXR8EESmZQNIWyORROonQWxdOfo3+eHkzw/pNfnAAAAABJRU5ErkJggg==",
        ["discord.exe"] = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAYAAACqaXHeAAAA7UlEQVR42u3bsQ2DMBCFYU9zM2UBL+F5PIUH8gCpLRFHAgmluDgohfH7i9chxH0YqnfhEZ9BOQEAAIYvtp7UU3pqT+vZJknbn6nsz2j/BHjfLE807GjyCMS34eNkb/rKyYhXAdKNB/9M+hUgLjT8kTgKYDc/9t7nYCMAecHhzz9GF8AWHv6IeQBJACB5AEUAoHgAVQCgegBNAKB5AJtIAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAHQB5Csy8iUp+ZqcfFFSviorX5amLs/CBCszLE2xNsfiJKuzAMjkBbcZju6Xu++lAAAAAElFTkSuQmCC",
    };
    private string micTest = "running";
    private bool effectMissing;
    private object? result;
    private string? flapping;
    private EngineState steady = new();

    /// <summary>States that differ from "main" in one thing.</summary>
    private void Configure(string scenario)
    {
        void Source(string id) => state = state with { SourceId = id, Live = new(true, "live") };
        void Problem(Injector injector) => state = state with { Injector = injector };
        void Outcome(string outcome, string message = "") => result = new { type = "setup.result", action = "install", outcome, message };
        state = state with { Injector = state.Injector with { MicInUse = state.Live.On } };
        switch (scenario)
        {
            case "waiting":
                state = state with { SourceId = "vlc.exe", Sources = [new("vlc.exe", "VLC media player", "vlc.exe"), .. state.Sources] };
                break;
            case "voicechat": Source("discord.exe"); break;
            case "system": Source("system"); break;
            case "replace": Source("spotify.exe"); state = state with { MuteMic = true, Gain = 1.4, Injector = new(true, MicInUse: true) }; break;
            case "nosource": state = state with { SourceId = "" }; break;
            case "noapps": state = state with { SourceId = "", Sources = [state.Sources[^1]] }; break;
            case "longnames":
                state = state with
                {
                    Mics = [new("mic-1", "Microphone Array (Intel Smart Sound Technology for Digital Microphones)", true)],
                    Sources = [new("long.exe", "Microsoft Visual Studio Installer Projects and Extensions Preview", "", true, true), .. state.Sources],
                };
                Source("long.exe");
                break;
            case "enhancements": Problem(new(true, EnhancementsOff: true)); break;
            case "update": Problem(new(true, NeedsUpdate: true)); break;
            case "notrunning": Problem(new(true, NotRunning: true)); break;
            case "muted": Source("spotify.exe"); state = state with { MicMutedInWindows = true, Injector = new(true, MicInUse: true) }; break;
            case "mutedindevice": Source("spotify.exe"); state = state with { MicMutedInWindows = true, MicMuteInDevice = true, Injector = new(true, MicInUse: true) }; break;
            case "restartpc": result = new { type = "setup.result", action = "install", outcome = "ok", message = "Somike is set up, but another audio service did not start again. Restart the PC.", restartPc = true }; break;
            case "repairing": Problem(new(true, EnhancementsOff: true)); state = state with { Setup = new(true, "Allow the Windows prompt. Sound pauses for a moment.") }; break;
            case "repairfailed": Problem(new(true, EnhancementsOff: true)); Outcome("failed", "Windows Audio did not start again"); break;
            case "driver": Outcome("refused"); break;
            case "cancelled" or "failed" or "refused":
                state = state with { View = "setup", Injector = new() };
                Outcome(scenario, scenario == "failed" ? "Windows Audio did not start again" : "");
                break;
            case "voice": voice = voice with { Settings = new(4, true, true, 0.9, true, -38, true) }; break;
            case "noaccess": micTest = "noaccess"; break;
            case "micfailed": micTest = "failed"; break;
            case "effectmissing": effectMissing = true; break;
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
            if (flapping is not null) Flap(flapping);
            if (result is not null && t > 0.3) { Emit(result); result = null; }
            var wave = 0.45 + 0.3 * Math.Sin(t * 3.1) + 0.15 * Math.Sin(t * 11);
            if (visible && state.Live.Phase == "live") Emit(new { type = "level", value = wave });
            if (micVisible && micTest == "running") Emit(new { type = "mic.meter", live = true, effect = !effectMissing, effectMissing, level = -40 + wave * 30, output = -38 + wave * 28, reduction = wave * 4, speech = 0.9, gateOpen = true, suppressing = voice.Settings.NoiseSuppression });
        }
    }

    private void Flap(string only)
    {
        bool Cause(string name) => only.Length == 0 || only == name;
        // The first and every second stretch of this length is the normal state.
        bool Odd(double seconds) => (int)(t / seconds) % 2 == 1;
        if (steady.Sources.Count == 0) steady = state with { Live = new(true, "live"), Injector = new(true, MicInUse: true) };
        var next = steady with { Gain = state.Gain, MuteMic = state.MuteMic, SourceId = state.SourceId, MicId = state.MicId, Setup = state.Setup };
        if (Cause("problem")) next = next with { MicMutedInWindows = Odd(0.7), Injector = next.Injector with { NotRunning = Odd(1.3), EffectPack = Odd(1.9) ? "Voice Clarity" : "", EnhancementsOff = Odd(0.3) } };
        if (Cause("live")) next = next with { Live = Odd(1.1) ? new(true, "error", "Audio changed, reconnecting") : Odd(0.8) ? new(true, "waiting") : new(true, "live"), Injector = next.Injector with { MicInUse = !Odd(0.9) } };
        if (Cause("apps")) next = next with { Sources = next.Sources.Where(a => a.Id != "vlc.exe" || Odd(1.7)).Select(a => a.System ? a : a with { Active = a.Active && !Odd(0.6), Running = !Odd(1.5) }).ToArray() };
        // Windows Audio restarts: for a moment there is no microphone at all.
        if (Cause("setup") && Odd(1.95)) next = next with { View = "setup", Mics = [], Injector = new() };
        var test = micTest;
        if (Cause("mic")) (micTest, effectMissing) = (Odd(2) ? "off" : Odd(1) ? "failed" : "running", Odd(0.5));
        var same = next with { Sources = state.Sources, Mics = state.Mics } == state && next.Sources.SequenceEqual(state.Sources) && next.Mics.SequenceEqual(state.Mics);
        if (!same) { state = next; Emit(new { type = "state", state }); }
        if (test == micTest || !micVisible) return;
        voice = voice with { Test = micTest };
        Emit(new { type = "mic.state", settings = voice.Settings, monitor = voice.Monitor, test = voice.Test });
    }

    private void Emit(object message) { if (ready) Received?.Invoke(JsonSerializer.Serialize(message, Json)); }
}
