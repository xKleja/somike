using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Somike.Engine;
using Somike.Services;

namespace Somike.Controls;

/// <summary>
/// What is playing, with previous, play or pause, next and seeking. Collapsed when nothing is. It listens to
/// Windows, and looks for missing covers, only while it is on screen.
/// </summary>
public sealed partial class NowPlayingCard : UserControl
{
    // Players often send the picture a moment after the title.
    private static readonly TimeSpan CoverDelay = TimeSpan.FromSeconds(1.5);
    private static EngineClient Engine => App.Current.Engine;

    private readonly INowPlayingSource source;
    private readonly DispatcherQueueTimer clock;
    private XamlRoot? host;
    private NowPlayingTrack? track;
    private SongKey? song;
    private byte[]? shownCover;
    private CancellationTokenSource? lookup;
    private int coverVersion;
    private bool active;

    public NowPlayingCard()
    {
        InitializeComponent();
        var queue = DispatcherQueue.GetForCurrentThread();
        source = App.Current.Options.Demo is { } scenario ? new NowPlayingDemo(scenario) : new NowPlayingWindows(queue);
        clock = queue.CreateTimer();
        clock.Interval = TimeSpan.FromMilliseconds(500);
        clock.Tick += (_, _) => ShowPosition();
        Loaded += (_, _) => { host = XamlRoot; host.Changed += OnHostChanged; Activate(host.IsHostVisible); };
        Unloaded += (_, _) => { if (host is not null) host.Changed -= OnHostChanged; Activate(false); };
    }

    /// <summary>Look for missing album covers online. Off until the owner passes the user's preference.</summary>
    public bool FetchCovers { get; set; }

    private void OnHostChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Activate(sender.IsHostVisible);

    private void Activate(bool value)
    {
        if (active == value) return;
        active = value;
        if (value)
        {
            Engine.StateChanged += OnState;
            source.Changed += Refresh;
            OnState();
            source.Start();
            Refresh();
        }
        else
        {
            Engine.StateChanged -= OnState;
            source.Changed -= Refresh;
            source.Stop();
            clock.Stop();
            CancelLookup();
        }
    }

    private void OnState() => source.Prefer(Engine.State.SourceId);

    private void Refresh()
    {
        track = source.Track;
        Visibility = track is null ? Visibility.Collapsed : Visibility.Visible;
        if (track is null) { clock.Stop(); CancelLookup(); song = null; ShowCover(null); return; }

        SetText(TitleText, track.Title);
        SetText(ArtistText, track.Artist);
        SetText(AppText, track.AppName);
        PreviousButton.IsEnabled = track.CanPrevious;
        PlayButton.IsEnabled = track.CanPlayPause;
        NextButton.IsEnabled = track.CanNext;
        PlayGlyph.Glyph = track.IsPlaying ? "\uE769" : "\uE768";
        var action = track.IsPlaying ? "Pause" : "Play";
        if (AutomationProperties.GetName(PlayButton) != action)
        {
            AutomationProperties.SetName(PlayButton, action);
            ToolTipService.SetToolTip(PlayButton, action);
        }

        var known = track.Length > TimeSpan.Zero;
        Seek.Visibility = known && track.CanSeek ? Visibility.Visible : Visibility.Collapsed;
        Progress.Visibility = known && !track.CanSeek ? Visibility.Visible : Visibility.Collapsed;
        Seek.Maximum = Progress.Maximum = Math.Max(track.Length.TotalSeconds, 1);
        ShowPosition();
        if (known && track.IsPlaying) clock.Start(); else clock.Stop();
        RefreshCover();
    }

    private void ShowPosition()
    {
        if (track is null) return;
        var seconds = track.PositionNow.TotalSeconds;
        if (track.CanSeek) Seek.EngineValue = seconds; else Progress.Value = seconds;
    }

    private void RefreshCover()
    {
        // The length often arrives late, so it does not make another song.
        var key = track!.Song with { Length = default };
        if (track.Cover is not null) { CancelLookup(); song = key; ShowCover(track.Cover); return; }
        if (key == song) return;
        song = key;
        CancelLookup();
        ShowCover(null);
        if (FetchCovers && track.IsSong && App.Current.Options.Demo is null) _ = LookUpAsync(key);
    }

    private async Task LookUpAsync(SongKey key)
    {
        var cancel = (lookup = new()).Token;
        try
        {
            await Task.Delay(CoverDelay, cancel);
            var length = track?.Length ?? default;
            var picture = await Task.Run(() => NowPlayingCovers.Default.FindAsync(key with { Length = length }, cancel), cancel);
            if (picture is not null && !cancel.IsCancellationRequested && song == key) ShowCover(picture);
        }
        catch (OperationCanceledException) { if (song == key) song = null; }  // ask again when the flyout reopens
    }

    private void CancelLookup()
    {
        lookup?.Cancel();
        lookup = null;
    }

    /// <summary>Fades to the picture, or to the symbol behind it.</summary>
    private async void ShowCover(byte[]? data)
    {
        if (ReferenceEquals(data, shownCover)) return;
        shownCover = data;
        var version = ++coverVersion;
        BitmapImage? image = null;
        if (data is not null)
        {
            // The stream must outlive decoding, so it is not disposed here.
            image = new() { DecodePixelHeight = 80, DecodePixelType = DecodePixelType.Logical };
            try { await image.SetSourceAsync(new MemoryStream(data).AsRandomAccessStream()); }
            catch (Exception) { image = null; }  // not a picture: WIC reports many different errors
            if (version != coverVersion) return;
        }
        var (next, last) = CoverA.Opacity > 0 ? (CoverB, CoverA) : (CoverA, CoverB);
        next.Source = image;
        next.Opacity = image is null ? 0 : 1;
        last.Opacity = 0;
    }

    private async void OnPrevious(object sender, RoutedEventArgs e) => await source.PreviousAsync();
    private async void OnPlayPause(object sender, RoutedEventArgs e) => await source.PlayPauseAsync();
    private async void OnNext(object sender, RoutedEventArgs e) => await source.NextAsync();
    private async void OnSeek(double seconds) => await source.SeekAsync(TimeSpan.FromSeconds(seconds));

    private static void SetText(TextBlock block, string text)
    {
        if (block.Text == text) return;
        block.Text = text;
        ShowTooltip(block);
    }

    // The full text as a tooltip, only when it is cut off.
    private void OnTrimmed(TextBlock sender, IsTextTrimmedChangedEventArgs args) => ShowTooltip(sender);
    private static void ShowTooltip(TextBlock sender) => ToolTipService.SetToolTip(sender, sender.IsTextTrimmed ? sender.Text : null);
}
