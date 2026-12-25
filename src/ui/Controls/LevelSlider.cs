using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Somike.Controls;

/// <summary>
/// A Slider for a value the engine owns. While the user moves it, the engine's echo is held back (it would
/// pull the thumb to an older position) and changes are sent at most 25 times per second, the last one always.
/// </summary>
public sealed partial class LevelSlider : Slider
{
    private readonly DispatcherQueueTimer send, settle;
    private bool held, applying, unsent;
    private double engineValue;

    public LevelSlider()
    {
        // Implicit styles are not applied to subclasses: without this it gets the old Windows 10 look.
        Style = (Style)Application.Current.Resources["DefaultSliderStyle"];
        var queue = DispatcherQueue.GetForCurrentThread();
        send = Timer(queue, 40, () => { if (unsent && (SendWhileDragging || !held)) Flush(); });
        settle = Timer(queue, 400, ApplyEngineValue);
        ValueChanged += OnValueChanged;
        // The slider marks pointer events as handled.
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => held = true), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => Release()), true);
        AddHandler(PointerCanceledEvent, new PointerEventHandler((_, _) => Release()), true);
        AddHandler(PointerCaptureLostEvent, new PointerEventHandler((_, _) => Release()), true);
        Unloaded += (_, _) => { if (unsent) Flush(); send.Stop(); settle.Stop(); held = false; };
    }

    /// <summary>Raised for changes by the user only.</summary>
    public event Action<double>? UserChanged;

    /// <summary>While dragging, values this close to <see cref="Neutral"/> stick to it. The keyboard is not affected.</summary>
    public double SnapRange { get; set; }
    /// <summary>The value that changes nothing: 100 % or 0 dB.</summary>
    public double Neutral { get; set; }

    /// <summary>False: a drag is sent once, when it ends.</summary>
    public bool SendWhileDragging { get; set; } = true;

    public double EngineValue
    {
        get => engineValue;
        set
        {
            engineValue = value;
            if (!held && !unsent && !settle.IsRunning) ApplyEngineValue();
        }
    }

    public void Reset() => Value = Neutral;

    private void OnValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        // Before loading, only the XAML parser changes the value (Minimum and Maximum move it).
        if (applying || !IsLoaded) return;
        if (held && Value != Neutral && Math.Abs(Value - Neutral) <= SnapRange) { Value = Neutral; return; }
        unsent = true;
        settle.Start();
        if (!send.IsRunning && (SendWhileDragging || !held)) Flush();
    }

    private void Flush()
    {
        unsent = false;
        send.Start();
        UserChanged?.Invoke(Value);
    }

    private void Release()
    {
        if (!held) return;
        held = false;
        if (unsent && !send.IsRunning) Flush();
        settle.Start();
    }

    private void ApplyEngineValue()
    {
        if (held) return;
        applying = true;
        Value = engineValue;
        applying = false;
    }

    private static DispatcherQueueTimer Timer(DispatcherQueue queue, int milliseconds, Action action)
    {
        var timer = queue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => action();
        return timer;
    }
}
