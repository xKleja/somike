using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Somike.Pages;
using Somike.Services;
using Windows.Graphics;

namespace Somike;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        Navigate(App.Current.Options.Page);
    }

    public void Navigate(string tag) =>
        Nav.SelectedItem = tag == "settings" ? Nav.SettingsItem
            : Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag) ?? Nav.MenuItems[0];

    private void OnNavigate(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = args.IsSettingsSelected ? typeof(SettingsPage) : (args.SelectedItem as NavigationViewItem)?.Tag switch
        {
            "mic" => typeof(MicPage),
            "soundboard" => typeof(SoundboardPage),
            _ => typeof(HomePage),
        };
        if (PageFrame.CurrentSourcePageType != page) PageFrame.Navigate(page, null, args.RecommendedNavigationTransitionInfo);
    }

    /// <summary>Development: renders the window off screen, without taking focus.</summary>
    public async Task CaptureAsync(string file)
    {
        var o = App.Current.Options;
        Root.RequestedTheme = o.Theme == "light" ? ElementTheme.Light : ElementTheme.Dark;
        Root.Background = new SolidColorBrush(o.Theme == "light" ? Windows.UI.Color.FromArgb(255, 243, 243, 243) : Windows.UI.Color.FromArgb(255, 32, 32, 32));
        AppWindow.IsShownInSwitchers = false;
        AppWindow.MoveAndResize(new RectInt32(-30000, -30000, o.Width > 0 ? o.Width : 1000, o.Height > 0 ? o.Height : 720));
        AppWindow.Show(false);
        await Task.Delay(1500);
        if (!Nav.SettingsItem.Equals(Nav.SelectedItem) && o.Page == "settings") { Navigate("settings"); await Task.Delay(600); }
        await Screenshot.SaveAsync(Root, file);
    }
}
