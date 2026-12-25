using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Somike.Engine;
using Somike.Services;

namespace Somike.Pages;

public sealed record AutoStopChoice(int Minutes, string Text);

public sealed partial class SettingsPage : Page
{
    private static EngineClient Engine => App.Current.Engine;

    public SettingsPage()
    {
        InitializeComponent();
        AutostartSwitch.IsOn = Autostart.IsEnabled;
        LiveRecorder.UsedBy = key => SoundHotkeys.UsedBy(key, SoundHotkeys.Live);
        LiveRecorder.Changed += key => Engine.Send("app.set", new { liveHotkey = key });
    }

    public AppPreferences Preferences => App.Current.Preferences;
    public UpdateChecker Updates => UpdateChecker.Shared;
    public string VersionText { get; } = $"Somike {UpdateChecker.Installed}";

    public int ThemeIndex
    {
        get => (int)Preferences.Theme;
        set { if (value >= 0) Preferences.Theme = (AppTheme)value; }
    }

    public IReadOnlyList<AutoStopChoice> AutoStopChoices { get; } = Choices(App.Current.Preferences.AutoStopMinutes);

    // object: SelectedItem is one, and x:Bind does not cast back.
    public object? AutoStop
    {
        get => AutoStopChoices.First(c => c.Minutes == Preferences.AutoStopMinutes);
        set { if (value is AutoStopChoice choice) Preferences.AutoStopMinutes = choice.Minutes; }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Engine.StateChanged += ShowState;
        Engine.SettingsChanged += ShowSettings;
        Engine.SetupFinished += ShowSetupResult;
        ShowState();
        ShowSettings();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Engine.StateChanged -= ShowState;
        Engine.SettingsChanged -= ShowSettings;
        Engine.SetupFinished -= ShowSetupResult;
    }

    // ---- state -> controls

    private void ShowSettings()
    {
        LiveRecorder.Show(Engine.Settings.LiveHotkey, Engine.Settings.LiveHotkeyFailed);
    }

    private void ShowState()
    {
        var state = Engine.State;
        var mic = state.Mics.FirstOrDefault(m => m.Id == state.MicId);
        var installed = mic is not null && state.Injector.Installed;
        MicCard.Header = mic?.Name ?? "No microphone";
        MicCard.Description = state.Setup.Busy ? state.Setup.Message
            : installed ? "Somike is set up on this microphone" : mic is not null ? "Somike isn't set up on this microphone yet" : "Connect a microphone to use Somike";
        MicButton.Content = installed ? "Remove" : "Go to Home";
        MicButton.Tag = installed;
        MicCard.IsEnabled = !state.Setup.Busy;
        RepairCard.IsEnabled = installed && !state.Setup.Busy;
    }

    private void ShowSetupResult(SetupResult result)
    {
        SetupNotice.IsOpen = result.Outcome != "cancelled";
        SetupNotice.Severity = result.Outcome == "ok" ? InfoBarSeverity.Success : InfoBarSeverity.Error;
        SetupNotice.Message = result.Message.Length > 0 ? result.Message : (result.Outcome, result.Action) switch
        {
            ("ok", "uninstall") => "Somike is removed from this microphone.",
            ("ok", _) => "Somike is set up again.",
            (_, "uninstall") => "Somike could not be removed. Nothing was changed.",
            _ => "The repair didn't work. Open the logs to see why.",
        };
    }

    // ---- actions

    private void OnAutostartToggled(object sender, RoutedEventArgs e)
    {
        if (AutostartSwitch.IsOn == Autostart.IsEnabled) return;
        if (Autostart.TrySet(AutostartSwitch.IsOn)) return;
        AutostartSwitch.IsOn = Autostart.IsEnabled;
        AutostartCard.Description = Autostart.IsBlockedByUser
            ? "Somike is switched off under Windows Settings > Apps > Startup. Switch it on there."
            : "Windows doesn't allow this change.";
    }

    private async void OnUpdatesToggled(object sender, RoutedEventArgs e) { if (UpdateSwitch.IsOn) await Updates.CheckIfDueAsync(); }
    private async void OnCheckNow(object sender, RoutedEventArgs e) => await Updates.CheckNowAsync();
    private async void OnOpenRelease(object sender, RoutedEventArgs e)
    {
        if (Updates.Available is { } release) await Windows.System.Launcher.LaunchUriAsync(new Uri(release.PageUrl));
    }

    private async void OnMicButton(object sender, RoutedEventArgs e)
    {
        if (MicButton.Tag is not true) { App.Current.Window.Navigate("home"); return; }
        if (await SoundDialogs.ConfirmAsync(this, "Remove Somike from this microphone?",
            $"“{MicCard.Header}” goes back to how it was. Windows asks for permission, and all sound pauses for a moment. Your sounds and settings stay.", "Remove"))
            Send("uninstall");
    }

    private async void OnRepair(object sender, RoutedEventArgs e)
    {
        SetupNotice.IsOpen = false;
        await SetupDialog.RepairAsync(XamlRoot);
    }

    private void Send(string command)
    {
        SetupNotice.IsOpen = false;
        Engine.Send(command);
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e) => Engine.Send("openLogs");
    private async void OnLicense(object sender, RoutedEventArgs e) => await ShowTextAsync("Licence", Licenses.ReadLicense(), Licenses.ProjectUrl + "/blob/main/LICENSE");
    private async void OnNotices(object sender, RoutedEventArgs e) => await ShowTextAsync("Third-party notices", Licenses.ReadNotices(), Licenses.NoticesUrl);

    private async Task ShowTextAsync(string title, string? text, string url)
    {
        if (text is null) { await Windows.System.Launcher.LaunchUriAsync(new Uri(url)); return; }
        await SoundDialogs.ShowAsync(new ContentDialog
        {
            Title = title,
            CloseButtonText = "Close",
            Content = new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] } },
        }, this);
    }

    // ---- x:Bind helpers

    private string UpdateText(string result, bool checking)
    {
        if (checking) return "Asking GitHub";
        if (result.Length > 0) return result;
        var last = Preferences.LastUpdateCheck;
        return last == default ? "Not checked for updates yet" : $"Last checked {last.LocalDateTime:g}";
    }

    private bool Not(bool value) => !value;
    private Visibility IsNull(object? value) => value is null ? Visibility.Visible : Visibility.Collapsed;
    private Visibility IsNotNull(object? value) => value is null ? Visibility.Collapsed : Visibility.Visible;

    private static List<AutoStopChoice> Choices(int current)
    {
        static string Text(int minutes) => minutes switch
        {
            0 => "Never",
            60 => "After 1 hour",
            _ when minutes % 60 == 0 => $"After {minutes / 60} hours",
            _ => $"After {minutes} minutes",
        };
        // A value from ui.json that is not offered is kept.
        return new[] { 0, 15, 30, 60, 120, 240, current }.Distinct().Order().Select(m => new AutoStopChoice(m, Text(m))).ToList();
    }
}
