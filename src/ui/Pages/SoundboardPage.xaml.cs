using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>The sounds, and how they are played. Actions on a single sound are in SoundboardPage.Actions.cs.</summary>
public sealed partial class SoundboardPage : Page
{
    private const double MinTileWidth = 240, MinTileHeight = 60, TileGap = 4;
    private const double RulerHeight = 52;  // at the normal text size
    private const double OneRowToolbar = 420;

    private static EngineClient Engine => App.Current.Engine;
    private string filter = "";
    private bool syncing, dragging, showing;
    private double tileWidth, tileHeight = MinTileHeight, textScale = 1;

    public SoundboardPage()
    {
        InitializeComponent();
        RegisterDialogs();
        typing = DispatcherQueue.CreateTimer();
        typing.Interval = TypingPause;
        typing.IsRepeating = false;
        typing.Tick += (_, _) => SearchOnline();
        Items.CollectionChanged += OnItemsChanged;
        StopRecorder.UsedBy = key => SoundHotkeys.UsedBy(key, SoundHotkeys.StopAll);
        StopRecorder.Changed += key => Engine.Send("sb.hotkey", new { id = SoundHotkeys.StopAll, vk = key.Vk, mods = key.Mods, label = key.Label });
    }

    public ObservableCollection<SoundItem> Items { get; } = [];

    /// <summary>The engine always names a stop key (perhaps an empty one), so without it nothing has arrived yet.</summary>
    private static bool HasLibrary => Engine.Library.Settings.StopHotkey is not null;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Engine.LibraryChanged += ShowLibrary;
        Engine.PlayingChanged += ShowPlaying;
        Engine.SearchCompleted += OnSearchCompleted;
        Engine.OnlineStateChanged += OnOnlineState;
        ShowLibrary();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Engine.LibraryChanged -= ShowLibrary;
        Engine.PlayingChanged -= ShowPlaying;
        Engine.SearchCompleted -= OnSearchCompleted;
        Engine.OnlineStateChanged -= OnOnlineState;
        typing.Stop();
        StopPreview();
    }

    // ---- state -> controls

    private void ShowLibrary()
    {
        var library = Engine.Library;
        var count = library.Sounds.Count;
        PageLoading.IsActive = !HasLibrary;
        var empty = HasLibrary && count == 0 && filter.Length == 0;
        EmptyPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        AddButton.Visibility = StopCommand.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        Tools.Visibility = HasLibrary ? Visibility.Visible : Visibility.Collapsed;
        SyncMore();
        if (!dragging) SyncItems();
        ShowPlaying();
        ShowNotice();

        showing = true;
        var s = library.Settings;
        ShowVolume(MicVolume, MicVolumeText, s.MicVolume);
        ShowVolume(MonitorVolume, MonitorVolumeText, s.MonitorVolume);
        MonitorSwitch.IsOn = s.Monitor;
        MonitorVolume.IsEnabled = s.Monitor;
        StopRecorder.Show(s.StopHotkey, s.StopHotkeyFailed);
        showing = false;
    }

    private void ShowPlaying()
    {
        var playing = Engine.Playing;
        foreach (var item in Items.Concat(More.Where(i => i.IsOwn)))
            item.SetPlaying(playing.Playing.FirstOrDefault(p => p.Id == item.Id), playing.Loading.Contains(item.Id));
        StopCommand.IsEnabled = playing.Playing.Count > 0 || More.Any(i => i.IsPreviewing);
    }

    private void ShowNotice()
    {
        var library = Engine.Library;
        var taken = library.Sounds.FirstOrDefault(s => s.HotkeyFailed);
        Notice.IsOpen = HasLibrary && (!library.Ready || taken is not null || library.Settings.StopHotkeyFailed);
        if (!Notice.IsOpen) return;
        if (!library.Ready)
        {
            Notice.Severity = InfoBarSeverity.Informational;
            Notice.Message = "Only you can hear these sounds. Set up Somike on your microphone so that others hear them too.";
            NoticeButton.Content = "Go to Home";
            NoticeButton.Tag = null;
        }
        else
        {
            Notice.Severity = InfoBarSeverity.Warning;
            Notice.Message = taken is null ? "Another program uses the hotkey that stops all sounds." : $"Another program uses the hotkey of “{taken.Name}”.";
            NoticeButton.Content = "Change hotkey";
            NoticeButton.Tag = taken?.Id ?? SoundHotkeys.StopAll;
        }
    }

    private void ShowVolume(Slider slider, TextBlock text, double value)
    {
        var percent = Math.Round(value * 100);
        // An answer to an earlier step of a drag must not pull the thumb back.
        if (slider.FocusState == FocusState.Unfocused || slider.Tag is null) slider.Value = percent;
        slider.Tag = percent;
        text.Text = $"{slider.Value:0}%";
    }

    // ---- the list

    /// <summary>Makes Items match the library (or the search) with as few changes as possible, so scrolling and focus stay.</summary>
    private void SyncItems()
    {
        IEnumerable<Sound> sounds = Engine.Library.Sounds;
        // A sound added from "More sounds" stays there until the search changes.
        if (filter.Length > 0) sounds = sounds.Where(s => s.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) && More.All(m => m.Id != s.Id));
        var target = sounds.ToList();
        var wanted = target.Select(s => s.Id).ToHashSet();
        syncing = true;
        for (var i = Items.Count - 1; i >= 0; i--) if (!wanted.Contains(Items[i].Id)) Items.RemoveAt(i);
        var known = Items.ToDictionary(i => i.Id);
        for (var i = 0; i < target.Count; i++)
        {
            if (!known.TryGetValue(target[i].Id, out var item)) { Items.Insert(i, new SoundItem(target[i])); continue; }
            if (Items[i] != item) Items.Move(Items.IndexOf(item), i);
            if (item.Sound == target[i]) continue;
            item.Update(target[i]);
            if (Board.ContainerFromItem(item) is { } container) AutomationProperties.SetName(container, item.ToString());
        }
        syncing = false;
        Board.CanReorderItems = Board.CanDragItems = filter.Length == 0;
        NoMatch.Visibility = filter.Length is > 0 and < MinOnlineQuery && Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Dragging a tile (or moving it with the keyboard) removes and inserts it here.</summary>
    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (syncing || e.NewItems is not [SoundItem item]) return;
        Engine.Send("sb.move", new { id = item.Id, index = e.NewStartingIndex });
    }

    private void OnReorderStarting(object sender, DragItemsStartingEventArgs e) => dragging = true;
    private void OnReorderCompleted(ListViewBase sender, DragItemsCompletedEventArgs e) => dragging = false;

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue) AutomationProperties.SetName(args.ItemContainer, args.Item.ToString());
    }

    private void OnBoardSizeChanged(object sender, SizeChangedEventArgs e) => Arrange();

    private void OnRulerSizeChanged(object sender, SizeChangedEventArgs e)
    {
        textScale = Math.Max(1, e.NewSize.Height / RulerHeight);
        tileHeight = Math.Max(MinTileHeight, Math.Ceiling(e.NewSize.Height) + 8);
        Arrange();
    }

    /// <summary>Columns, tile size and toolbar for the width of the page and the text size.</summary>
    private void Arrange()
    {
        if (Board.ActualWidth == 0) return;
        var page = (Thickness)Application.Current.Resources["PagePadding"];
        var side = Math.Max(page.Left, (Board.ActualWidth - (double)Application.Current.Resources["PageMaxWidth"]) / 2);
        var width = Board.ActualWidth - 2 * side + TileGap;
        Board.Padding = new Thickness(side, page.Top, side - TileGap, page.Bottom);
        HeaderPanel.Width = width - TileGap;
        MorePanel.Width = width;
        var columns = Math.Max(1, Math.Floor(width / (MinTileWidth * textScale + TileGap)));
        // Whole screen pixels, rounded down: tiles that are a fraction too wide drop a column.
        var scale = XamlRoot?.RasterizationScale ?? 1;
        tileWidth = Math.Floor((width * scale - 1) / columns) / scale;
        SetTileSize(Board);
        SetTileSize(MoreBoard);

        // The search box gets a row of its own when the buttons would squeeze it.
        var oneRow = width >= OneRowToolbar * textScale;
        Grid.SetColumnSpan(FilterBox, oneRow ? 1 : 2);
        FilterBox.Margin = new Thickness(0, 0, 0, oneRow ? 0 : 8);
        Grid.SetRow(ToolButtons, oneRow ? 0 : 1);
        MoreLinks.Orientation = oneRow ? Orientation.Horizontal : Orientation.Vertical;
    }

    private void OnMoreSizeChanged(object sender, SizeChangedEventArgs e) => SetTileSize(MoreBoard);

    private void SetTileSize(GridView board)
    {
        if (tileWidth == 0 || board.ItemsPanelRoot is not ItemsWrapGrid panel) return;
        panel.ItemWidth = tileWidth;
        panel.ItemHeight = tileHeight + TileGap;
    }

    private void OnNameTrimmed(TextBlock sender, IsTextTrimmedChangedEventArgs args) =>
        ToolTipService.SetToolTip(sender, sender.IsTextTrimmed ? sender.Text : null);

    // ---- playback settings

    private void OnMicVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (showing || MicVolumeText is null) return;
        MicVolumeText.Text = $"{e.NewValue:0}%";
        Engine.Send("sb.settings", new { micVolume = e.NewValue / 100 });
    }

    private void OnMonitorVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (showing || MonitorVolumeText is null) return;
        MonitorVolumeText.Text = $"{e.NewValue:0}%";
        Engine.Send("sb.settings", new { monitorVolume = e.NewValue / 100 });
    }

    private void OnMonitorToggled(object sender, RoutedEventArgs e)
    {
        if (!showing && MonitorSwitch.IsOn != Engine.Library.Settings.Monitor) Engine.Send("sb.settings", new { monitor = MonitorSwitch.IsOn });
    }
}
