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
/// What is playing, with previous, play or pause and next. It listens to Windows, and looks for missing covers, only
/// while it is on screen.
/// </summary>
public sealed partial class NowPlayingCard : UserControl
{
    // Players often send the picture a moment after the title.
    private static readonly TimeSpan CoverDelay = TimeSpan.FromSeconds(1.5);
    private static EngineClient Engine => App.Current.Engine;

    private readonly INowPlayingSource source;
    private NowPlayingTrack? track;
    private SongKey? song;
    private byte[]? shownCover;
    private CancellationTokenSource? lookup;
    private int coverVersion;
    private bool active;
    // A player that closes one session and opens the next is gone for a moment only.
    private readonly DispatcherQueueTimer gone;

    public NowPlayingCard()
    {
        InitializeComponent();
        var queue = DispatcherQueue.GetForCurrentThread();
        gone = queue.CreateTimer();
        gone.Interval = TimeSpan.FromSeconds(2.25);
        gone.IsRepeating = false;
        gone.Tick += (_, _) => Show(source!.Track);
        source = App.Current.Options.Demo is { } scenario ? new NowPlayingDemo(scenario) : new NowPlayingWindows(queue);
    }

    public bool HasTrack => track is not null;
    public event Action? HasTrackChanged;

    /// <summary>Look for missing album covers online. Off until the owner passes the user's preference.</summary>
    public bool FetchCovers { get; set; }

    /// <summary>The flyout calls this when it is shown and hidden. The last song shows at once, then follows Windows.</summary>
    public void SetActive(bool value)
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
            gone.Stop();
            CancelLookup();
        }
    }

    private void OnState() => source.Prefer(Engine.State.SourceId);

    private void Refresh()
    {
        if (source.Track is null && HasTrack) { if (!gone.IsRunning) gone.Start(); return; }
        gone.Stop();
        Show(source.Track);
    }

    private void Show(NowPlayingTrack? next)
    {
        var had = HasTrack;
        track = next;
        if (had != HasTrack) HasTrackChanged?.Invoke();
        if (track is null) { CancelLookup(); song = null; ShowCover(null); return; }

        SetText(TitleText, track.Title);
        SetText(ArtistText, track.Artist);
        SetText(AppText, track.AppName);
        PlayerIcon.Source = new AudioApp(track.Executable, track.AppName, track.Executable);
        PreviousButton.IsEnabled = track.CanPrevious;
        PlayButton.IsEnabled = track.CanPlayPause;
        NextButton.IsEnabled = track.CanNext;
        PlayGlyph.Glyph = track.IsPlaying ? "\uF8AE" : "\uF5B0";
        var action = track.IsPlaying ? "Pause" : "Play";
        if (AutomationProperties.GetName(PlayButton) != action)
        {
            AutomationProperties.SetName(PlayButton, action);
            ToolTipService.SetToolTip(PlayButton, action);
        }

        RefreshCover();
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

    /// <summary>The picture, or a neutral symbol.</summary>
    private async void ShowCover(byte[]? data)
    {
        if (ReferenceEquals(data, shownCover)) return;
        shownCover = data;
        var version = ++coverVersion;
        BitmapImage? image = null;
        if (data is not null)
        {
            // The stream must outlive decoding, so it is not disposed here.
            image = new() { DecodePixelHeight = 40, DecodePixelType = DecodePixelType.Logical };
            try { await image.SetSourceAsync(new MemoryStream(data).AsRandomAccessStream()); }
            catch (Exception) { image = null; }  // not a picture: WIC reports many different errors
            if (version != coverVersion) return;
        }
        Cover.Source = image;
        NoCover.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnPrevious(object sender, RoutedEventArgs e) => await source.PreviousAsync();
    private async void OnPlayPause(object sender, RoutedEventArgs e) => await source.PlayPauseAsync();
    private async void OnNext(object sender, RoutedEventArgs e) => await source.NextAsync();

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
