using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Somike.Engine;
using Somike.Services;

namespace Somike.Pages;

/// <summary>Shows the most important <see cref="SetupNotice"/> and carries out its action. Follows the engine by itself.</summary>
public sealed partial class SetupNoticeBar : UserControl
{
    private static EngineClient Engine => App.Current.Engine;
    private SetupNotice? shown, extra;

    public SetupNoticeBar()
    {
        InitializeComponent();
        SizeChanged += (_, e) => { if (e.NewSize.Width != e.PreviousSize.Width) Bar.MinHeight = 0; };
        Loaded += (_, _) => { StatusFeed.Current.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => { StatusFeed.Current.Changed -= Refresh; };
    }

    /// <summary>False on Home, where the status says that Windows mutes the microphone.</summary>
    public bool WithMute { get; set; } = true;

    /// <summary>A problem only the page knows about. Shown when there is nothing more important.</summary>
    public SetupNotice? Extra
    {
        get => extra;
        set { if (extra == value) return; extra = value; Refresh(); }
    }

    private void Refresh()
    {
        var state = StatusFeed.Current.State;
        var notice = SetupNotice.For(state, StatusFeed.Current.LastSetup, WithMute) ?? (state.View == "setup" ? null : extra);
        if (notice == shown) return;
        // One problem after another: a shorter text does not pull the page up again.
        Bar.MinHeight = shown is null || notice is null ? 0 : Bar.ActualHeight;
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
            case NoticeAction.UseDriverEffect: Engine.Send("setup", new { strategy = "composite" }); break;
            case NoticeAction.SoundSettings: await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:sound")); break;
            case NoticeAction.MicPrivacy: Engine.Send("mic.openPrivacy"); break;
        }
    }
}
