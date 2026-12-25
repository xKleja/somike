using System;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>
/// Turns the meter into one calm sentence. Judges the loudest moment of the last four seconds, so it does not
/// flicker between words. Speech that peaks at -18 to -6 dB is loud and clear with room to spare.
/// </summary>
public sealed class MicAdvice
{
    public const double Quietest = -60, GoodFrom = -18, GoodTo = -6;
    private const double Speech = -50;
    private readonly double[] levels = new double[80];  // 20 per second
    private int next;

    public MicAdvice() => Clear();

    public string Text { get; private set; } = "";

    public void Clear()
    {
        Array.Fill(levels, double.NegativeInfinity);
        Text = "Opening your microphone";
    }

    /// <summary>True when <see cref="Text"/> changed.</summary>
    public bool Add(VoiceMeter meter)
    {
        levels[next] = meter.Live ? meter.Level : double.NegativeInfinity;
        next = (next + 1) % levels.Length;
        var loudest = double.NegativeInfinity;
        foreach (var level in levels) loudest = Math.Max(loudest, level);
        var text = !meter.Live ? "Opening your microphone"
            : !meter.GateOpen && meter.Level > Speech ? "The noise gate is cutting you off"
            : loudest > GoodTo + 3 ? "Too loud. Turn the volume down a little"
            : loudest >= GoodFrom ? "Sounds good. Others hear you well"
            : loudest > -32 ? "A bit quiet. Turn the volume up a little"
            : loudest > Speech ? "Very quiet. Turn the volume up"
            : "Say something at your normal volume";
        if (text == Text) return false;
        Text = text;
        return true;
    }
}
