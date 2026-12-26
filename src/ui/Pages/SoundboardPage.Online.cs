using System;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>"More sounds": what the internet has for the search, under the user's own matches.</summary>
public sealed partial class SoundboardPage
{
    private const int MinOnlineQuery = 2;
    private static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(500);

    private readonly DispatcherQueueTimer typing;
    private string onlineQuery = "";
    private uint onlinePage;

    public ObservableCollection<SoundItem> More { get; } = [];

    private void OnFilterChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        var query = SoundText.CleanQuery(sender.Text);
        if (query == filter) return;
        filter = query;
        ClearOnline();
        ShowLibrary();
        if (query.Length >= MinOnlineQuery) typing.Start();
    }

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (typing.IsRunning) SearchOnline();
    }

    private void ClearOnline()
    {
        typing.Stop();
        StopPreview();
        onlineQuery = "";
        More.Clear();
        MorePanel.Visibility = Visibility.Collapsed;
    }

    private void SearchOnline()
    {
        typing.Stop();
        onlineQuery = filter;
        LoadOnline(1);
    }

    private void LoadOnline(uint page)
    {
        onlinePage = page;
        ShowOnlineStatus("", busy: true);
        Engine.Send("sb.search", new { query = onlineQuery, page });
    }

    private void OnSearchCompleted(SearchResults results)
    {
        if (onlineQuery.Length == 0 || results.Query != onlineQuery || results.Page != onlinePage) return;  // outdated
        if (results.Error.Length > 0) { ShowOnlineStatus("Can't search online right now.", busy: false); return; }

        foreach (var found in results.Items)
        {
            if (More.Any(i => i.Online!.Id == found.Id)) continue;
            var own = OwnSound(found);
            if (own is not null && Items.Any(i => i.Id == own.Id)) continue;  // already among the matches above
            var item = new SoundItem(found);
            if (own is not null) item.Update(own);
            More.Add(item);
        }
        ShowOnlineStatus(More.Count == 0 && Items.Count == 0 ? "No sounds found." : "", busy: false, canLoadMore: More.Count > 0 && results.Page < results.PageCount,
            canBrowse: More.Count > 0 || Items.Count == 0);
        ShowPlaying();
    }

    private void ShowOnlineStatus(string text, bool busy, bool canLoadMore = false, bool canBrowse = false)
    {
        MorePanel.Visibility = busy || text.Length > 0 || More.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MoreStatus.Text = text;
        MoreStatus.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MoreBusy.IsActive = busy;
        LoadMore.Visibility = canLoadMore ? Visibility.Visible : Visibility.Collapsed;
        BrowserSearch.Visibility = canBrowse ? Visibility.Visible : Visibility.Collapsed;
        BrowserSearch.Margin = new Thickness(canLoadMore ? 0 : -12, 0, 0, 0);
    }

    /// <summary>Added results become the user's sounds where they are; removed ones turn back.</summary>
    private void SyncMore()
    {
        foreach (var item in More)
        {
            var own = OwnSound(item.Online!);
            if (own is null) { if (item.IsOwn) item.Release(); }
            else if (item.Sound != own) item.Update(own);
        }
    }

    private static Sound? OwnSound(OnlineSound online) =>
        online.Url.Length == 0 ? null : Engine.Library.Sounds.FirstOrDefault(s => s.Credit?.Url == online.Url);

    private void OnOnlineState(string id, string state)
    {
        if (More.FirstOrDefault(i => i.Online!.Id == id) is not { } item) return;
        item.SetOnlineState(state);
        ShowPlaying();
    }

    private void StopPreview()
    {
        // The engine stops a preview when it is asked for a second time.
        if (More.FirstOrDefault(i => i.IsPreviewing) is { } item) Engine.Send("sb.preview", new { id = item.Online!.Id });
    }

    private void OnLoadMore(object sender, RoutedEventArgs e) => LoadOnline(onlinePage + 1);

    // Myinstants answers apps only with an account key, so its sounds may be missing from the list.
    private void OnBrowserSearch(object sender, RoutedEventArgs e) =>
        Engine.Send("sb.openLink", new { url = "https://www.myinstants.com/en/search/?name=" + Uri.EscapeDataString(onlineQuery) });

    private void OnAddOnline(object sender, RoutedEventArgs e) => AddOnline((SoundItem)((FrameworkElement)sender).DataContext);
    private void OnAddFromMenu(object sender, RoutedEventArgs e) => AddOnline(menuItem!);
    private static void AddOnline(SoundItem item) { if (item.CanAdd) Engine.Send("sb.add", new { id = item.Online!.Id }); }
    private void OnOpenPage(object sender, RoutedEventArgs e) => Engine.Send("sb.openLink", new { url = menuItem!.Online!.Url });
}
