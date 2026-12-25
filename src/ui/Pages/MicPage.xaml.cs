using System;
using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>How the user's own voice sounds. The microphone is open only while this page is on screen.</summary>
public sealed partial class MicPage : Page, INotifyPropertyChanged
{
    private static readonly SetupNotice NoAccess = new(InfoBarSeverity.Warning, "Windows blocks the microphone for desktop apps",
        "Somike can't show your level. Allow it in the Windows privacy settings.", NoticeAction.MicPrivacy, "Open settings");
    private static readonly SetupNotice Failed = new(InfoBarSeverity.Warning, "The microphone can't be opened",
        "It may be unplugged, or another app is using it alone. Somike keeps trying.");
    private static readonly SetupNotice EffectMissing = new(InfoBarSeverity.Warning, "Somike gets no answer from this microphone",
        "Repair it to use the settings on this page again.", NoticeAction.Repair, "Repair");

    private static EngineClient Engine => App.Current.Engine;
    private static bool windowVisible = true;
    private static event Action? WindowVisibleChanged;

    private readonly MicAdvice advice = new();
    // True while the engine state is written into the controls: their events are not the user's.
    private bool applying = true;
    private bool loaded, watching, effectMissing;
    private XamlRoot? host;

    public MicPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            loaded = true;
            Engine.StateChanged += Refresh;
            Engine.VoiceChanged += Refresh;
            Engine.Meter += OnMeter;
            WindowVisibleChanged += Refresh;
            host = XamlRoot;
            host.Changed += OnHostChanged;
            Refresh();
            GateCard.IsExpanded = Voice.Settings.Gate;
            SuppressionCard.IsExpanded = Voice.Settings.NoiseSuppression;
        };
        Unloaded += (_, _) =>
        {
            loaded = false;
            Engine.StateChanged -= Refresh;
            Engine.VoiceChanged -= Refresh;
            Engine.Meter -= OnMeter;
            WindowVisibleChanged -= Refresh;
            if (host is not null) host.Changed -= OnHostChanged;
            Watch(false);
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public VoiceState Voice { get; private set; } = Engine.Voice;
    public SetupNotice? Problem { get; private set; }
    public bool NeedsSetup { get; private set; }
    public bool IsReady { get; private set; }
    /// <summary>False: others hear nothing, or the microphone as it is, whatever is set here.</summary>
    public bool OthersHearLevel { get; private set; } = true;

    /// <summary>
    /// The main window calls this when it is shown, hidden, minimised or restored, whichever page is open.
    /// Hiding is also noticed without it (XamlRoot), minimising may not be.
    /// </summary>
    public static void SetWindowVisible(bool visible)
    {
        if (windowVisible == visible) return;
        windowVisible = visible;
        WindowVisibleChanged?.Invoke();
    }

    // Also raised for every resize step.
    private void OnHostChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (sender.IsHostVisible != watching) Refresh();
    }

    private void Refresh()
    {
        applying = true;
        var state = Engine.State;
        Voice = Engine.Voice;
        NeedsSetup = state.View == "setup";
        IsReady = !NeedsSetup && state.Sources.Count > 0;  // no sources: the first state has not arrived
        Problem = Voice.Test switch { "noaccess" => NoAccess, "failed" => Failed, _ => effectMissing ? EffectMissing : null };
        OthersHearLevel = !effectMissing && !state.Injector.EnhancementsOff && !state.MicMutedInWindows;
        PropertyChanged?.Invoke(this, new(null));
        applying = false;
        Watch(loaded && windowVisible && IsReady && host is { IsHostVisible: true });
        if (Problem == NoAccess || Problem == Failed) ShowNoLevel("No level right now");
        else ShowAdvice();
    }

    private void Watch(bool visible)
    {
        if (watching == visible) return;
        watching = visible;
        effectMissing = false;
        ShowNoLevel("");
        Engine.Send("mic.visible", new { value = visible });
    }

    private void ShowNoLevel(string text)
    {
        advice.Clear();
        AdviceText.Text = text.Length > 0 ? text : advice.Text;
        VoiceMeter.Clear();
        OutputMeter.Clear();
        GateMeter.Clear();
    }

    // Praise for the level would be wrong while others hear something else.
    private void ShowAdvice() => AdviceText.Text =
        Engine.State.MicMutedInWindows ? "Others can't hear your voice"
        : !OthersHearLevel ? "Others hear the plain microphone, without the settings below"
        : advice.Text;

    private void OnMeter(VoiceMeter meter)
    {
        if (!watching || Problem == NoAccess || Problem == Failed) return;
        VoiceMeter.Value = GateMeter.Value = meter.Live ? meter.Level : -100;
        OutputMeter.Value = meter.Live ? meter.Output : -100;
        if (advice.Add(meter)) ShowAdvice();
        if (meter.EffectMissing == effectMissing) return;
        effectMissing = meter.EffectMissing;
        Refresh();
    }

    private void OnGain(double value) => Set("gainDb", value);
    private void OnStrength(double value) => Set("suppression", value / 100);
    private void OnLimit(double value) => Set("gateDb", value);

    private void OnSetting(object sender, RoutedEventArgs e)
    {
        var toggle = (ToggleSwitch)sender;
        if (applying) return;
        Set((string)toggle.Tag, toggle.IsOn);
        // The slider that belongs to it is what the user wants next.
        if (toggle.IsOn && (string)toggle.Tag == "gate") GateCard.IsExpanded = true;
        if (toggle.IsOn && (string)toggle.Tag == "noiseSuppression") SuppressionCard.IsExpanded = true;
    }

    private static void Set<T>(string name, T value) => Engine.Send("mic.set", new { settings = new Dictionary<string, T> { [name] = value } });

    private void OnMonitor(object sender, RoutedEventArgs e)
    {
        if (!applying) Engine.Send("mic.monitor", new { value = ((ToggleSwitch)sender).IsOn });
    }

    private void OnRecommended(object sender, RoutedEventArgs e) => Engine.Send("mic.recommended");
    private void OnReset(object sender, RoutedEventArgs e) => Engine.Send("mic.reset");
    private void OnGoHome(object sender, RoutedEventArgs e) => App.Current.Window.Navigate("home");

    private bool CanRecommend(VoiceSettings s) => s is not { HighPass: true, NoiseSuppression: true, Suppression: 1, Gate: false, Compressor: true, Limiter: true };
    private bool CanReset(VoiceSettings s) => s != new VoiceSettings();
    private bool IsRunning(string test) => test == "running";
    private double Percent(double value) => value * 100;
    private Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
