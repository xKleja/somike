using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Somike.Engine;
using Somike.Services;

namespace Somike.Pages;

/// <summary>How the user's own voice sounds. The microphone is open only while this page is on screen.</summary>
public sealed partial class MicPage : Page, INotifyPropertyChanged
{
    private static readonly SetupNotice NoAccess = new(InfoBarSeverity.Warning, "Windows blocks the microphone for desktop apps",
        "Somike can't show your level. Allow it in the Windows privacy settings.", NoticeAction.MicPrivacy, "Open settings");
    private static readonly SetupNotice Failed = new(InfoBarSeverity.Warning, "The microphone can't be opened",
        "If it is plugged in, a restart of Windows Audio can help. Repair does that, and all sound pauses for a moment.", NoticeAction.Repair, "Repair");
    private static readonly SetupNotice EffectMissing = new(InfoBarSeverity.Warning, "Somike gets no answer from this microphone",
        "Repair it to use the settings on this page again.", NoticeAction.Repair, "Repair");

    private static EngineClient Engine => App.Current.Engine;
    private static bool windowVisible = true;
    private static event Action? WindowVisibleChanged;

    private readonly MicAdvice advice = new();
    // A problem shows after it lasted a second and goes after two good ones. The engine opens the microphone again and
    // again while it fails, and says "off" in between.
    private readonly Settled<SetupNotice?> problem = new(null);
    private readonly Settled<string> sentence = new("");
    private readonly DispatcherQueueTimer again;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    // True while the engine state is written into the controls: their events are not the user's.
    private bool applying = true;
    private bool loaded, watching, effectMissing;
    private string test = "off";
    private XamlRoot? host;

    public MicPage()
    {
        InitializeComponent();
        again = DispatcherQueue.CreateTimer();
        again.IsRepeating = false;
        again.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            loaded = true;
            StatusFeed.Current.Changed += Refresh;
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
            StatusFeed.Current.Changed -= Refresh;
            Engine.VoiceChanged -= Refresh;
            Engine.Meter -= OnMeter;
            WindowVisibleChanged -= Refresh;
            if (host is not null) host.Changed -= OnHostChanged;
            again.Stop();
            Watch(false);
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public VoiceState Voice { get; private set; } = Engine.Voice;
    public SetupNotice? Problem => problem.Value;
    public bool HasLevel => Problem != NoAccess && Problem != Failed;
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
        var state = StatusFeed.Current.State;
        Voice = Engine.Voice;
        NeedsSetup = state.View == "setup";
        IsReady = !NeedsSetup && state.Sources.Count > 0;  // no sources: the first state has not arrived
        if (Voice.Test != "off") test = Voice.Test;
        var now = test switch { "noaccess" => NoAccess, "failed" => Failed, _ => effectMissing ? EffectMissing : null };
        if (watching) problem.Update(now, clock.Elapsed, Problem is null ? StatusCalm.Worse : StatusCalm.Better);
        OthersHearLevel = Problem != EffectMissing && !StatusText.Blocked(state) && !state.MicMutedInWindows;
        PropertyChanged?.Invoke(this, new(null));
        applying = false;
        Watch(loaded && windowVisible && IsReady && host is { IsHostVisible: true });
        if (!HasLevel) ClearMeters();
        ShowSentence();
        again.Stop();
        if (watching && Earlier(problem.Due, sentence.Due) is { } due)
        {
            again.Interval = TimeSpan.FromMilliseconds(Math.Max((due - clock.Elapsed).TotalMilliseconds, 0) + 10);
            again.Start();
        }
    }

    private static TimeSpan? Earlier(TimeSpan? a, TimeSpan? b) => a is null || b < a ? b : a;

    private void Watch(bool visible)
    {
        if (watching == visible) return;
        watching = visible;
        effectMissing = false;
        test = "off";
        advice.Clear();
        ClearMeters();
        Engine.Send("mic.visible", new { value = visible });
    }

    private void ClearMeters()
    {
        VoiceMeter.Clear();
        OutputMeter.Clear();
        GateMeter.Clear();
    }

    // Praise for the level would be wrong while others hear something else.
    private void ShowSentence()
    {
        var next = !HasLevel ? "No level right now"
            : StatusFeed.Current.State.MicMutedInWindows ? "Others can't hear your voice"
            : !OthersHearLevel ? "Others hear the plain microphone, without the settings below"
            : advice.Text;
        // Only the way out of "Opening your microphone" is worth hurrying.
        var wait = sentence.Value.Length == 0 || (sentence.Value == MicAdvice.Opening && HasLevel) ? TimeSpan.Zero : TimeSpan.FromSeconds(0.75);
        if (sentence.Update(next, clock.Elapsed, wait)) AdviceText.Text = sentence.Value;
    }

    private void OnMeter(VoiceMeter meter)
    {
        if (!watching || !HasLevel) return;
        if (meter.Live)
        {
            VoiceMeter.Value = GateMeter.Value = meter.Level;
            OutputMeter.Value = meter.Output;
        }
        else ClearMeters();
        advice.Add(meter);
        ShowSentence();
        if (!meter.Live || meter.EffectMissing == effectMissing) return;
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
    private double Opaque(bool value) => value ? 1 : 0;
    private double Percent(double value) => value * 100;
    private Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
