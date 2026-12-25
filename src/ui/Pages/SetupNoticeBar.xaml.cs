using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>Shows the most important <see cref="SetupNotice"/> and carries out its action. Follows the engine by itself.</summary>
public sealed partial class SetupNoticeBar : UserControl
{
    private static EngineClient Engine => App.Current.Engine;
    private SetupResult? last;
    private SetupNotice? shown, extra;

    public SetupNoticeBar()
    {
        InitializeComponent();
        Loaded += (_, _) => { Engine.StateChanged += Refresh; Engine.SetupFinished += OnFinished; Refresh(); };
        Unloaded += (_, _) => { Engine.StateChanged -= Refresh; Engine.SetupFinished -= OnFinished; };
    }

    /// <summary>A problem only the page knows about. Shown when there is nothing more important.</summary>
    public SetupNotice? Extra
    {
        get => extra;
        set { if (extra == value) return; extra = value; Refresh(); }
    }

    private void OnFinished(SetupResult result)
    {
        if (result.Action != "install") return;
        last = result;
        Refresh();
    }

    private void Refresh()
    {
        if (Engine.State.Setup.Busy) last = null;
        var notice = SetupNotice.For(Engine.State, last) ?? (Engine.State.View == "setup" ? null : extra);
        if (notice == shown) return;
        shown = notice;
        Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
        if (notice is null) return;
        Bar.Severity = notice.Severity;
        Bar.Title = notice.Title;
        Bar.Message = notice.Message;
        ActionButton.Content = notice.Button;
        ActionButton.Visibility = notice.Action == NoticeAction.None ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OnAction(object sender, RoutedEventArgs e)
    {
        switch (shown?.Action)
        {
            case NoticeAction.Repair: await SetupDialog.RepairAsync(XamlRoot); break;
            case NoticeAction.UseDriverEffect: last = null; Engine.Send("setup", new { strategy = "composite" }); break;
            case NoticeAction.SoundSettings: await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:sound")); break;
            case NoticeAction.MicPrivacy: Engine.Send("mic.openPrivacy"); break;
        }
    }
}
