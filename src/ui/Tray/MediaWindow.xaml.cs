using System;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Somike.Controls;

namespace Somike.Tray;

/// <summary>The media card: a panel of its own above the flyout, as in the Windows quick settings. The flyout moves, shows and hides it.</summary>
public sealed partial class MediaWindow : Window
{
    private readonly Action dismiss;

    public MediaWindow(Action dismiss)
    {
        InitializeComponent();
        this.dismiss = dismiss;
        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        AppWindow.Closing += (_, e) => { e.Cancel = true; dismiss(); };
    }

    public NowPlayingCard Card => NowPlaying;
    public Microsoft.UI.Xaml.Controls.Grid Panel => Root;
    public nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) { args.Handled = true; dismiss(); }
}
