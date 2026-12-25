using System;
using System.Collections.Generic;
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
    private const string Play = "\uF5B0", Stop = "\uEE95";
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
    /// <summary>The hotkey, key by key.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasKeys), nameof(HasNoKeys))] public partial IReadOnlyList<string> Keys { get; private set; } = [];
    public bool HasKeys => Keys.Count > 0;
    public bool HasNoKeys => Keys.Count == 0;
    [ObservableProperty] public partial bool IsKeyTaken { get; private set; }
    [ObservableProperty] public partial bool IsBroken { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool IsPlaying { get; private set; }
    [ObservableProperty] public partial bool HasProgress { get; private set; }
    /// <summary>0..100</summary>
    [ObservableProperty] public partial double Progress { get; private set; }
    /// <summary>Play or stop; empty while loading or broken.</summary>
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
        IsBroken = sound.Broken;
        IsKeyTaken = sound.HotkeyFailed && !sound.Broken;
        Keys = sound.Broken || sound.Hotkey.IsEmpty ? [] : HotkeyKeyboard.Parts(sound.Hotkey.Vk, sound.Hotkey.Mods, HotkeyKeyboard.CurrentLayout);
        // The engine only says that it cannot be played, not why.
        Caption = sound.Broken ? "The file is missing or can't be read." : SoundText.Length(sound.DurationMs);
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
        IsOwn = IsBroken = IsKeyTaken = HasProgress = false;
        Keys = [];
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
    public override string ToString() => SoundText.Join(Name, Caption, Keys.Count == 0 ? "" : $"hotkey {string.Join("+", Keys)}{(IsKeyTaken ? ", used by another program" : "")}");

    private void UpdateGlyph() => Glyph = IsLoading ? "" : IsPlaying ? Stop : IsBroken ? "" : Play;
}
