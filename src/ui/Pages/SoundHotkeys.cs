using System.Linq;
using Somike.Engine;

namespace Somike.Pages;

internal static class SoundHotkeys
{
    public const string Live = "\0live", StopAll = "";

    /// <summary>What else in Somike has this hotkey, or null. <paramref name="self"/> is a sound id, Live or StopAll.</summary>
    public static string? UsedBy(Hotkey hotkey, string self)
    {
        bool Same(Hotkey? other) => other is { IsEmpty: false } && other.Vk == hotkey.Vk && other.Mods == hotkey.Mods;
        var engine = App.Current.Engine;
        if (self != Live && Same(engine.Settings.LiveHotkey)) return "turning Somike on and off";
        if (self != StopAll && Same(engine.Library.Settings.StopHotkey)) return "stopping all sounds";
        return engine.Library.Sounds.FirstOrDefault(s => s.Id != self && Same(s.Hotkey)) is { } sound ? $"“{sound.Name}”" : null;
    }
}
