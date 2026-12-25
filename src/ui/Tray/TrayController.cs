using System;
using Microsoft.UI.Dispatching;
using Somike.Engine;
using Somike.Services;

namespace Somike.Tray;

/// <summary>Keeps the tray icon right and turns its clicks into the flyout, the menu or the window.</summary>
internal sealed class TrayController : IDisposable
{
    private const uint Callback = Native.WM_APP + 1;
    private readonly uint taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    private readonly SingleInstance host;
    private readonly EngineClient engine;
    private readonly DispatcherQueueTimer retry, click;
    private readonly TrayIcon icon;
    private FlyoutWindow? flyout;
    private bool ignoreSelect;
    private int attempts;
    private (int X, int Y) pointer;

    public TrayController(SingleInstance host, EngineClient engine, DispatcherQueue dispatcher)
    {
        (this.host, this.engine) = (host, engine);
        icon = new TrayIcon(host.Window.Handle, Callback);
        Notifications.Presenter = icon.Notify;
        engine.StateChanged += Refresh;
        // Theme and scale changes arrive before the taskbar has finished applying them, and at sign-in the taskbar
        // may not exist yet: look again shortly after.
        retry = dispatcher.CreateTimer();
        retry.Interval = TimeSpan.FromSeconds(1);
        retry.IsRepeating = false;
        retry.Tick += (_, _) => { Refresh(); if (!icon.IsAdded && ++attempts < 60) retry.Start(); };
        // The second press of a double click usually follows within this time: then only the window opens. It is short
        // enough that a single click still feels immediate.
        click = dispatcher.CreateTimer();
        click.Interval = TimeSpan.FromMilliseconds(120);
        click.IsRepeating = false;
        click.Tick += (_, _) => OpenFlyout(byKeyboard: false);
        Native.AllowDarkMenus();
        Refresh();
        if (!icon.IsAdded) retry.Start();
        host.Message = OnMessage;
        dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () => { if (this.host.Message is not null) Flyout.Prepare(); });
    }

    public bool IsFlyoutVisible => flyout?.IsOpen == true;
    public TrayIcon Icon => icon;

    private FlyoutWindow Flyout => flyout ??= new FlyoutWindow();

    public void Dispose()
    {
        engine.StateChanged -= Refresh;
        retry.Stop();
        click.Stop();
        Notifications.Presenter = null;
        host.Message = null;
        icon.Dispose();
        flyout?.Dismiss();
    }

    private void Refresh()
    {
        if (App.Current.Options.Hidden) return;
        var status = Status.Of(engine.State);
        icon.Show(status.Icon, status.Tooltip);
    }

    private nint? OnMessage(uint message, nint w, nint l)
    {
        if (message == taskbarCreated) { icon.Forget(); attempts = 0; Refresh(); retry.Start(); return 0; }
        switch (message)
        {
            case Callback: OnIcon((uint)(l & 0xFFFF), (short)(w & 0xFFFF), (short)(w >> 16 & 0xFFFF)); return 0;
            // The icon has moved with the screens, so the flyout would hang in the wrong place.
            case Native.WM_DISPLAYCHANGE: flyout?.Dismiss(); Refresh(); retry.Start(); return null;
            case Native.WM_SETTINGCHANGE or Native.WM_THEMECHANGED: Refresh(); retry.Start(); return null;
            case Native.WM_CLOSE: App.Current.Quit(); return 0;
            case Native.WM_QUERYENDSESSION: return 1;
            case Native.WM_ENDSESSION: if (w != 0) App.Current.Quit(); return 0;
            default: return null;
        }
    }

    private void OpenFlyout(bool byKeyboard)
    {
        if (Flyout.IsOpen) return;
        Flyout.Open(icon.TryGetRect(out var rect) ? rect : new NativeRect { Left = pointer.X, Top = pointer.Y, Right = pointer.X + 1, Bottom = pointer.Y + 1 }, byKeyboard);
    }

    private void OnIcon(uint message, int x, int y)
    {
        switch (message)
        {
            // The press has already taken the focus from an open flyout and closed it; the click must not reopen it.
            case Native.WM_LBUTTONDOWN: ignoreSelect = Flyout.IsOpen || Flyout.ClosedJustNow; break;
            case Native.NIN_SELECT when ignoreSelect: ignoreSelect = false; Flyout.Dismiss(); break;
            case Native.NIN_SELECT: pointer = (x, y); click.Start(); break;
            case Native.NIN_KEYSELECT: pointer = (x, y); OpenFlyout(byKeyboard: true); break;
            case Native.WM_LBUTTONDBLCLK: click.Stop(); ignoreSelect = true; App.Current.ShowWindow(); Flyout.Dismiss(); break;
            case Native.WM_CONTEXTMENU: click.Stop(); Flyout.Dismiss(); TrayMenu.Show(host.Window.Handle, x, y); break;
            case Native.NIN_BALLOONUSERCLICK: App.Current.ShowWindow(); break;
        }
    }
}
