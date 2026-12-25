using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Somike.Controls;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>
/// One tile: a sound of the user, or one found online. A found sound that is added becomes the user's
/// without leaving its place.
/// </summary>
public sealed partial class SoundItem : ObservableObject
{
    private const string Play = "\uE768", Stop = "\uEE95", Warning = "\uE7BA";
    private string onlineState = "idle";

    public SoundItem(Sound sound) { Sound = sound; Update(sound); }

    public SoundItem(OnlineSound online)
    {
        Online = online;
        SetOnlineState(online.State);
    }

    /// <summary>The user's sound; null while it is only a search result.</summary>
    public Sound? Sound { get; private set; }
    public OnlineSound? Online { get; }
    public string Id => Sound?.Id ?? "";

    [ObservableProperty] public partial string Name { get; private set; } = "";
    [ObservableProperty] public partial string Caption { get; private set; } = "";
    [ObservableProperty] public partial bool HasProblem { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool IsPlaying { get; private set; }
    [ObservableProperty] public partial bool HasProgress { get; private set; }
    /// <summary>0..100</summary>
    [ObservableProperty] public partial double Progress { get; private set; }
    /// <summary>Play, stop, or a warning; empty while loading.</summary>
    [ObservableProperty] public partial string Glyph { get; private set; } = Play;
    [ObservableProperty] public partial bool IsOwn { get; private set; }
    [ObservableProperty] public partial bool CanAdd { get; private set; }
    [ObservableProperty] public partial bool IsAdding { get; private set; }

    public string AddName => $"Add {Name}";

    /// <summary>Also turns a search result into a sound of the user.</summary>
    public void Update(Sound sound)
    {
        Sound = sound;
        IsOwn = true;
        CanAdd = IsAdding = false;
        Name = sound.Name;
        var key = HotkeyKeyboard.Text(sound.Hotkey.Vk, sound.Hotkey.Mods);
        Caption = sound.Broken ? "Can't be played"
            : SoundText.Join(SoundText.Length(sound.DurationMs), sound.HotkeyFailed ? $"{key} is taken" : key);
        HasProblem = sound.HotkeyFailed && !sound.Broken;
        UpdateGlyph();
    }

    /// <summary>The user removed an added sound: it is a search result again.</summary>
    public void Release()
    {
        Sound = null;
        SetOnlineState("idle");
    }

    public void SetPlaying(PlayingSound? playing, bool loading)
    {
        IsPlaying = HasProgress = playing is not null;
        IsLoading = loading && playing is null;
        Progress = playing is { Len: > 0 } ? Math.Min(100, playing.Pos * 100.0 / playing.Len) : 0;
        UpdateGlyph();
    }

    public void SetOnlineState(string state)
    {
        onlineState = state;
        if (Sound is not null || Online is null) return;
        IsOwn = HasProblem = HasProgress = false;
        Name = Online.Title.Length > 0 ? Online.Title : "Untitled sound";
        Caption = state == "failed" ? "Couldn't be downloaded"
            : SoundText.Join(SoundText.Length(Online.DurationMs), SoundText.Source(Online.Source), SoundText.License(Online.License));
        IsPlaying = state == "previewing";
        IsLoading = state == "loading";
        IsAdding = state is "adding" or "added";  // "added" is over as soon as the library arrives
        CanAdd = !IsAdding;
        UpdateGlyph();
    }

    /// <summary>A preview is on, or about to start.</summary>
    public bool IsPreviewing => Sound is null && onlineState is "previewing" or "loading";

    /// <summary>Read by screen readers.</summary>
    public override string ToString() => SoundText.Join(Name, Caption);

    private void UpdateGlyph() => Glyph = IsLoading ? "" : IsPlaying ? Stop : Sound?.Broken == true ? Warning : Play;
}
