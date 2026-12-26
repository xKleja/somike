using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Somike.Engine;

// The JSON contract of docs/engine-contract.md.
public sealed record Hotkey(uint Vk = 0, uint Mods = 0, string Label = "")
{
    [JsonIgnore] public bool IsEmpty => Vk == 0;
}
public sealed record SetupProgress(bool Busy = false, string Message = "", bool Error = false);
public sealed record Mic(string Id, string Name, bool IsDefault = false, bool Installed = false);
public sealed record Injector(bool Installed = false, bool EnhancementsOff = false, bool NeedsUpdate = false,
    bool MicInUse = false, string EffectPack = "", bool NotRunning = false);
public sealed record AudioApp(string Id, string Name, string IconKey = "", bool Running = false, bool Active = false,
    bool System = false, bool VoiceChat = false);
public sealed record LiveStatus(bool On = false, string Phase = "off", string Message = "");
public sealed record EngineState
{
    public string View { get; init; } = "main";
    public SetupProgress Setup { get; init; } = new();
    public IReadOnlyList<Mic> Mics { get; init; } = [];
    public string MicId { get; init; } = "";
    public bool MicMutedInWindows { get; init; }
    /// <summary>The microphone mutes itself: sound sent by Somike still gets through while Windows shows it as muted.</summary>
    public bool MicMuteInDevice { get; init; }
    public Injector Injector { get; init; } = new();
    public IReadOnlyList<AudioApp> Sources { get; init; } = [];
    public string SourceId { get; init; } = "";
    public LiveStatus Live { get; init; } = new();
    public double Gain { get; init; } = 1;
    public bool MuteMic { get; init; }
}
public sealed record EngineSettings(Hotkey? LiveHotkey = null, bool LiveHotkeyFailed = false);
public sealed record Preflight
{
    public IReadOnlyList<string> UsingMic { get; init; } = [];
    public IReadOnlyList<string> Playing { get; init; } = [];
    public string EffectPack { get; init; } = "";
    public bool EnhancementsOff { get; init; }
    public bool DriverEffect { get; init; }
}
public sealed record SetupResult(string Action, string Outcome, string Message = "", string Id = "", bool RestartPc = false);
public sealed record VoiceSettings(double GainDb = 0, bool HighPass = false, bool NoiseSuppression = false,
    double Suppression = 1, bool Gate = false, double GateDb = -50, bool Compressor = false, bool Limiter = true);
public sealed record VoiceState(VoiceSettings Settings, bool Monitor = false, string Test = "off");
public sealed record VoiceMeter(bool Live = false, bool Effect = false, bool EffectMissing = false, double Level = -100,
    double Output = -100, double Reduction = 0, double Speech = -1, bool GateOpen = true, bool Suppressing = false);
public sealed record SoundCredit(string Title = "", string Creator = "", string License = "", string Url = "");
public sealed record Sound
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Emoji { get; init; } = "";
    public string Color { get; init; } = "";
    public double Volume { get; init; } = 1;
    public uint DurationMs { get; init; }
    public Hotkey Hotkey { get; init; } = new();
    public bool HotkeyFailed { get; init; }
    public bool Broken { get; init; }
    public SoundCredit? Credit { get; init; }
}
public sealed record BoardSettings(double MicVolume = 0.8, bool Monitor = true, double MonitorVolume = 0.5,
    Hotkey? StopHotkey = null, bool StopHotkeyFailed = false);
public sealed record SoundLibrary
{
    public bool Ready { get; init; }
    public BoardSettings Settings { get; init; } = new();
    public IReadOnlyList<Sound> Sounds { get; init; } = [];
}
public sealed record PlayingSound(string Id, uint Pos, uint Len);
public sealed record PlayingState
{
    public IReadOnlyList<PlayingSound> Playing { get; init; } = [];
    public IReadOnlyList<string> Loading { get; init; } = [];
}
public sealed record OnlineSound(string Id, string Title = "", string Creator = "", string License = "",
    string Source = "", string Url = "", uint DurationMs = 0, string State = "idle");
public sealed record SearchResults
{
    public string Query { get; init; } = "";
    public uint Page { get; init; } = 1;
    public uint PageCount { get; init; }
    public uint Total { get; init; }
    public string Error { get; init; } = "";
    public string Warning { get; init; } = "";
    public IReadOnlyList<OnlineSound> Items { get; init; } = [];
}
