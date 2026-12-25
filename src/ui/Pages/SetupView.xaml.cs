using System.ComponentModel;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>The one-time setup of a microphone. Says what will happen, then starts it.</summary>
public sealed partial class SetupView : UserControl, INotifyPropertyChanged
{
    private static EngineClient Engine => App.Current.Engine;
    private string checkedFor = "", mic = "", outcome = "";
    private SetupResult? last;

    public SetupView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Engine.StateChanged += Refresh;
            Engine.PreflightReceived += OnPreflight;
            Engine.SetupFinished += OnFinished;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            Engine.StateChanged -= Refresh;
            Engine.PreflightReceived -= OnPreflight;
            Engine.SetupFinished -= OnFinished;
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Preflight? Check { get; private set; }
    public bool HasMic { get; private set; }
    public bool NoMic => !HasMic;
    public bool Busy { get; private set; }

    private void Refresh()
    {
        var state = Engine.State;
        HasMic = state.Mics.Count > 0;
        Busy = state.Setup.Busy;
        if (Busy || mic != state.MicId) last = null;  // the result belongs to one microphone
        mic = state.MicId;
        StartButton.IsEnabled = !Busy && state.Mics.Any(m => m.Id == state.MicId);
        BusyText.Text = state.Setup.Message;
        ShowResult(state.Setup);
        PropertyChanged?.Invoke(this, new(null));

        // Who would be interrupted depends on the microphone and on what is running now.
        var key = string.Join('|', state.Sources.Where(a => a.Active).Select(a => a.Id).Order().Prepend(state.MicId));
        if (!HasMic || Busy || key == checkedFor) return;
        checkedFor = key;
        Engine.Send("setup.check");
    }

    private void ShowResult(SetupProgress setup)
    {
        outcome = Busy ? "" : last?.Outcome ?? (setup.Error ? "failed" : "");
        (Result.Severity, Result.Title, Result.Message, ResultButton.Content) = outcome switch
        {
            "refused" => (InfoBarSeverity.Warning, SetupText.DriverEffectTitle, SetupText.DriverEffect, SetupText.DriverEffectButton),
            "failed" => (InfoBarSeverity.Error, "Somike could not be set up", SetupText.Sentence(last?.Message is { Length: > 0 } text ? text : setup.Message), "Open logs"),
            _ => (InfoBarSeverity.Informational, "Setup was cancelled", "Nothing was changed. Somike needs the Windows permission once. You can try again any time.", ""),
        };
        ResultButton.Visibility = Show(outcome is "refused" or "failed");
        Result.IsOpen = outcome is "cancelled" or "refused" or "failed";
    }

    private void OnPreflight(Preflight check)
    {
        Check = check;
        PropertyChanged?.Invoke(this, new(nameof(Check)));
    }

    private void OnFinished(SetupResult result)
    {
        last = result.Action == "install" && result.Outcome != "ok" ? result : null;
        checkedFor = "";
        Refresh();
        if (!Result.IsOpen) return;
        Result.UpdateLayout();  // it has no size to scroll to before
        Result.StartBringIntoView(new() { AnimationDesired = false });
    }

    private void OnStart(object sender, RoutedEventArgs e) => Engine.Send("setup");

    private void OnResultAction(object sender, RoutedEventArgs e)
    {
        if (outcome == "refused") Engine.Send("setup", new { strategy = "composite" }); else Engine.Send("openLogs");
    }

    private Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
