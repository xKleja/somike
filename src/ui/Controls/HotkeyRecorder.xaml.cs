using System;
using System.Collections.Generic;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Somike.Engine;
using Windows.System;
using Windows.UI.Core;

namespace Somike.Controls;

/// <summary>
/// Shows a global hotkey and records a new one. The host sends the result to the engine in
/// <see cref="Changed"/>; an empty hotkey means none.
/// </summary>
public sealed partial class HotkeyRecorder : UserControl
{
    private static readonly HotkeyCapture Capture = new(on => App.Current.Engine.Send("hotkey.capture", new { value = on }));
    private Hotkey value = new();
    private bool failed;
    private bool recording;
    private string label = "Hotkey";

    public HotkeyRecorder()
    {
        InitializeComponent();
        ToolTipService.SetToolTip(Clear, "Remove hotkey");
        Render();
    }

    public event Action<Hotkey>? Changed;

    /// <summary>Returns who else in Somike uses the combination ("Air horn"), or null.</summary>
    public Func<Hotkey, string?>? UsedBy { get; set; }

    /// <summary>What the hotkey does, for screen readers: "Hotkey for Air horn".</summary>
    public string Label { get => label; set { label = value; Render(); } }

    public bool IsRecording => recording;

    /// <param name="usedElsewhere">Another program already has this combination.</param>
    public void Show(Hotkey? hotkey, bool usedElsewhere = false)
    {
        hotkey ??= new();
        if (hotkey.Vk == value.Vk && hotkey.Mods == value.Mods && usedElsewhere == failed) return;
        (value, failed) = (hotkey, usedElsewhere);
        if (recording) return;
        SetMessage(failed ? "Another program uses this hotkey." : "", problem: failed);
        Render();
    }

    public void StartRecording()
    {
        if (recording) return;
        recording = true;
        App.Current.Window.Activated += OnWindowActivated;
        Capture.Begin(this, StopRecording);
        Record.Focus(FocusState.Programmatic);
        SetMessage("Esc cancels.");
        Render();
    }

    public void StopRecording()
    {
        if (!recording) return;
        recording = false;
        App.Current.Window.Activated -= OnWindowActivated;
        Capture.End(this);
        SetMessage(failed ? "Another program uses this hotkey." : "", problem: failed);
        Render();
    }

    private void OnRecordClick(object sender, RoutedEventArgs e)
    {
        if (recording) StopRecording(); else StartRecording();
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        StopRecording();
        Record.Focus(FocusState.Programmatic);
        Commit(new Hotkey(), "");
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!recording) return;
        var vk = (uint)e.Key;
        var mods = HeldModifiers();
        // Tab still leaves the control, so the keyboard is never trapped.
        if (vk == (uint)VirtualKey.Tab && (mods & ~HotkeyRules.Shift) == 0) return;
        e.Handled = true;
        if (e.KeyStatus.WasKeyDown) return;  // key repeat, and the Enter or Space that started recording
        if (vk == (uint)VirtualKey.Escape && mods == 0) { StopRecording(); return; }
        if (HotkeyRules.IsModifier(vk)) { Render(); return; }

        var problem = HotkeyRules.IsNumberPadOff(vk, e.KeyStatus.ScanCode, e.KeyStatus.IsExtendedKey)
            ? HotkeyProblem.NumberPadOff : HotkeyRules.Check(vk, mods);
        if (problem != HotkeyProblem.None) { SetMessage(HotkeyRules.Explain(problem), problem: true); return; }

        var hotkey = new Hotkey(vk, mods, HotkeyKeyboard.Text(vk, mods));
        if (UsedBy?.Invoke(hotkey) is { } other) { SetMessage($"{hotkey.Label} is already used for {other}. Press another one.", problem: true); return; }

        var character = HotkeyKeyboard.AltGrCharacter(vk, mods, HotkeyKeyboard.CurrentLayout);
        var note = character is not null ? $"You can't type {character} with AltGr while Somike runs."
            : HotkeyRules.TakesCommonShortcut(vk, mods) ? $"{hotkey.Label} stops working in other programs while Somike runs."
            : "";
        StopRecording();
        Commit(hotkey, note);
    }

    private void OnPreviewKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (!recording) return;
        e.Handled = true;
        Render();
    }

    private void Commit(Hotkey hotkey, string note)
    {
        value = hotkey;
        failed = false;
        SetMessage(note);
        Render();
        Changed?.Invoke(hotkey);
    }

    private void OnLostFocus(object sender, RoutedEventArgs e) => StopRecording();
    private void OnUnloaded(object sender, RoutedEventArgs e) => StopRecording();
    private void OnWindowActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs e)
    {
        if (e.WindowActivationState == WindowActivationState.Deactivated) StopRecording();
    }

    private TextAlignment AlignText(HorizontalAlignment side) => side == HorizontalAlignment.Right ? TextAlignment.Right : TextAlignment.Left;

    private static uint HeldModifiers()
    {
        static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        return (Down(VirtualKey.Menu) ? HotkeyRules.Alt : 0) | (Down(VirtualKey.Control) ? HotkeyRules.Control : 0)
            | (Down(VirtualKey.Shift) ? HotkeyRules.Shift : 0)
            | (Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows) ? HotkeyRules.Win : 0);
    }

    private void Render()
    {
        Record.IsChecked = recording;
        IReadOnlyList<string> parts = recording ? HotkeyKeyboard.Modifiers(HeldModifiers())
            : value.IsEmpty ? [] : HotkeyKeyboard.Parts(value.Vk, value.Mods, HotkeyKeyboard.CurrentLayout);
        Keys.Children.Clear();
        foreach (var part in parts) Keys.Children.Add(new ContentControl { Content = part, ContentTemplate = (DataTemplate)Resources["KeyTemplate"], IsTabStop = false });
        Keys.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Hint.Text = recording ? (parts.Count > 0 ? "…" : "Press keys") : value.IsEmpty ? "Set hotkey" : "";
        Hint.Visibility = Hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Clear.Visibility = value.IsEmpty || recording ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(Record, recording ? $"{label}, press the keys" : value.IsEmpty ? $"{label}, not set" : $"{label}, {string.Join("+", parts)}");
        AutomationProperties.SetName(Clear, $"{label}, remove");
    }

    private void SetMessage(string text, bool problem = false)
    {
        Message.Text = text;
        Message.Style = (Style)Resources[problem ? "ProblemText" : "NoteText"];
        Message.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (text.Length > 0) FrameworkElementAutomationPeer.FromElement(Message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
