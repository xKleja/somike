using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Somike.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;

namespace Somike.Pages;

public sealed partial class SoundboardPage
{
    private static readonly string[] AudioFiles = [".mp3", ".wav", ".flac", ".m4a", ".aac", ".wma", ".ogg", ".oga", ".opus", ".mp4", ".webm"];
    private SoundItem? menuItem;

    /// <summary>Development: what --dialog can open for a screenshot. No menus: they open their own window, on the desktop.</summary>
    private void RegisterDialogs()
    {
        var open = Screenshot.Dialogs;
        open["edit"] = () => _ = EditAsync(Items[1]);
        open["remove"] = () => _ = RemoveAsync(Items[0]);
        foreach (var query in new[] { "horn", "rain", "slow", "offline", "zzz" })
            open["search-" + query] = () => FilterBox.Text = query;
    }

    // ---- adding

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary, CommitButtonText = "Add" };
        foreach (var type in AudioFiles) picker.FileTypeFilter.Add(type);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Current.Window));
        try { Import((await picker.PickMultipleFilesAsync()).Select(f => f.Path)); }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { CrashLog.Write(error, "File picker"); }
    }

    private void OnFilesOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Add to soundboard";
        e.Handled = true;
    }

    private async void OnFilesDropped(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.Handled = true;
        var deferral = e.GetDeferral();
        try { Import((await e.DataView.GetStorageItemsAsync()).OfType<StorageFile>().Select(f => f.Path)); }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { CrashLog.Write(error, "Dropped files"); }
        finally { deferral.Complete(); }
    }

    private static void Import(IEnumerable<string> files)
    {
        var paths = files.Where(p => p.Length > 0).ToArray();
        if (paths.Length > 0) Engine.Send("sb.import", new { paths });
    }

    // ---- commands

    private void OnPlay(object sender, ItemClickEventArgs e)
    {
        var item = (SoundItem)e.ClickedItem;
        if (item.IsBroken) { ShowMenu((GridView)sender, item); return; }
        if (item.IsOwn) Engine.Send(item.IsPlaying ? "sb.stop" : "sb.play", new { id = item.Id });
        else Engine.Send("sb.preview", new { id = item.Online!.Id });
    }

    private void OnStopAll(object sender, RoutedEventArgs e) => Engine.Send("sb.stopAll");
    private void OnOpenFolder(object sender, RoutedEventArgs e) => Engine.Send("sb.openFolder");

    private async void OnNoticeAction(object sender, RoutedEventArgs e)
    {
        if (NoticeButton.Tag is not string id) GoHome();
        else if (id == SoundHotkeys.StopAll) OptionsButton.Flyout.ShowAt(OptionsButton);
        else if (Items.FirstOrDefault(i => i.Id == id) is { } item) await EditAsync(item);
    }

    private void GoHome()
    {
        App.Current.Window.Navigate("home");
        // Home may already be the selected item, with this page opened from it.
        if (ReferenceEquals(Frame?.Content, this) && Frame.CanGoBack) Frame.GoBack();
    }

    // ---- one sound: the same menu from the button, a right click, and the keyboard

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var button = (FrameworkElement)sender;
        menuItem = button.DataContext as SoundItem;
        if (menuItem is not null) SoundMenu.ShowAt(button, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight });
    }

    private void ShowMenu(GridView board, SoundItem item)
    {
        menuItem = item;
        if (board.ContainerFromItem(item) is FrameworkElement tile) SoundMenu.ShowAt(tile, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
    }

    private void OnContextRequested(UIElement sender, ContextRequestedEventArgs e)
    {
        var board = (GridView)sender;
        menuItem = e.OriginalSource is GridViewItem container ? board.ItemFromContainer(container) as SoundItem
            : (e.OriginalSource as FrameworkElement)?.DataContext as SoundItem;
        if (menuItem is null) return;
        e.Handled = true;
        var menu = menuItem.IsOwn ? SoundMenu : OnlineMenu;
        if (e.TryGetPosition(board, out var point)) menu.ShowAt(board, new FlyoutShowOptions { Position = point });
        else menu.ShowAt((FrameworkElement)e.OriginalSource);
    }

    private void OnMenuOpening(object? sender, object e)
    {
        if (menuItem is null) return;
        var index = Items.IndexOf(menuItem);
        // Removing is what helps with a broken sound, so it comes first there.
        var broken = menuItem.IsBroken;
        RemoveBrokenItem.Visibility = RetryItem.Visibility = BrokenLine.Visibility = broken ? Visibility.Visible : Visibility.Collapsed;
        TestItem.Visibility = RemoveLine.Visibility = RemoveItem.Visibility = broken ? Visibility.Collapsed : Visibility.Visible;
        MoveItem.IsEnabled = filter.Length == 0 && Items.Count > 1;
        MoveFirst.IsEnabled = MoveBack.IsEnabled = index > 0;
        MoveLast.IsEnabled = MoveForward.IsEnabled = index < Items.Count - 1;
    }

    private void OnOnlineMenuOpening(object? sender, object e)
    {
        if (menuItem?.Online is not { } online) return;
        AddItem.IsEnabled = menuItem.CanAdd;
        PageItem.IsEnabled = online.Url.Length > 0;
        PageItem.Text = online.Source.Length > 0 ? $"Open on {SoundText.Source(online.Source)}" : "Open its page";
    }

    private async void OnBoardKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewItem container || ((GridView)sender).ItemFromContainer(container) is not SoundItem { IsOwn: true } item) return;
        if (e.Key is not (VirtualKey.F2 or VirtualKey.Delete)) return;
        e.Handled = true;
        await (e.Key == VirtualKey.F2 ? EditAsync(item) : RemoveAsync(item));
    }

    private void OnTest(object sender, RoutedEventArgs e) => Engine.Send("sb.test", new { id = menuItem!.Id });
    private void OnRetry(object sender, RoutedEventArgs e) => Engine.Send("sb.play", new { id = menuItem!.Id });
    private async void OnEdit(object sender, RoutedEventArgs e) => await EditAsync(menuItem!);
    private async void OnRemove(object sender, RoutedEventArgs e) => await RemoveAsync(menuItem!);
    private void OnMoveFirst(object sender, RoutedEventArgs e) => Move(menuItem!, 0);
    private void OnMoveBack(object sender, RoutedEventArgs e) => Move(menuItem!, Items.IndexOf(menuItem!) - 1);
    private void OnMoveForward(object sender, RoutedEventArgs e) => Move(menuItem!, Items.IndexOf(menuItem!) + 1);
    private void OnMoveLast(object sender, RoutedEventArgs e) => Move(menuItem!, Items.Count - 1);

    private async Task EditAsync(SoundItem item)
    {
        await SoundDialogs.ShowAsync(new SoundEditDialog(item.Sound!), this);
        Focus(item);
    }

    private async Task RemoveAsync(SoundItem item)
    {
        var index = Items.IndexOf(item);
        if (!await SoundDialogs.ConfirmAsync(this, $"Remove “{item.Name}”?", "Somike deletes its copy of the sound. The file you added it from stays where it is.", "Remove"))
        {
            Focus(item);
            return;
        }
        Engine.Send("sb.remove", new { id = item.Id });
        // The engine's answer takes the tile away; keep the keyboard near it.
        if (index >= 0 && Items.Count > 1) Focus(Items[index + 1 < Items.Count ? index + 1 : index - 1]);
    }

    private void Move(SoundItem item, int index)
    {
        if (index < 0 || index >= Items.Count) return;
        Items.Move(Items.IndexOf(item), index);
        Board.ScrollIntoView(item);
        Focus(item);
    }

    private void Focus(SoundItem item) =>
        DispatcherQueue.TryEnqueue(() => ((Board.ContainerFromItem(item) ?? MoreBoard.ContainerFromItem(item)) as Control)?.Focus(FocusState.Programmatic));
}
