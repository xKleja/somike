using System;
using Somike.Services;

namespace Somike.Tray;

/// <summary>The right-click menu: a real Windows menu, so keyboard, screen readers and high contrast just work.</summary>
internal static class TrayMenu
{
    private const int Toggle = 1, StopSounds = 2, Open = 3, Settings = 4, Quit = 5, Update = 6, FirstApp = 100;

    public static void Show(nint window, int x, int y)
    {
        var app = App.Current;
        var engine = app.Engine;
        var state = StatusFeed.Current.State;
        var apps = state.Sources;
        var menu = Native.CreatePopupMenu();
        try
        {
            Add(Open, "Open Somike");
            Native.SetMenuDefaultItem(menu, Open, 0);
            Separator();
            if (state.Injector.Installed)
            {
                Add(Toggle, state.Live.On ? "Stop sending" : "Start sending");
                var list = Native.CreatePopupMenu();
                for (var i = 0; i < apps.Count; i++)
                    Native.AppendMenu(list, Native.MFT_RADIOCHECK | (apps[i].Id == state.SourceId ? Native.MF_CHECKED : 0), FirstApp + i, apps[i].Name.Replace("&", "&&", StringComparison.Ordinal));
                Native.AppendMenu(menu, Native.MF_POPUP | (apps.Count == 0 ? Native.MF_GRAYED : 0), list, "App");
                if (engine.Playing.Playing.Count > 0) Add(StopSounds, "Stop sounds");
                Separator();
            }
            if (app.UpdateAvailable is not null) Add(Update, "Update available");
            Add(Settings, "Settings");
            Add(Quit, "Quit Somike");

            // Windows closes the menu on a click elsewhere only if its window is in front (documented for TrackPopupMenu).
            Native.SetForegroundWindow(window);
            var choice = Native.TrackPopupMenuEx(menu, Native.TPM_RIGHTBUTTON | Native.TPM_NONOTIFY | Native.TPM_RETURNCMD, x, y, window, 0);
            Native.PostMessage(window, Native.WM_NULL, 0, 0);
            Run(choice);
        }
        finally { Native.DestroyMenu(menu); }

        void Add(int id, string text) => Native.AppendMenu(menu, 0, id, text);
        void Separator() => Native.AppendMenu(menu, Native.MF_SEPARATOR, 0, null);
        void Run(int choice)
        {
            switch (choice)
            {
                case Toggle: engine.Send("setLive", new { value = !state.Live.On }); break;
                case StopSounds: engine.Send("sb.stopAll"); break;
                case Open: app.ShowWindow(); break;
                case Settings or Update: app.ShowWindow("settings"); break;
                case Quit: app.Quit(); break;
                case >= FirstApp when choice - FirstApp < apps.Count: engine.Send("selectSource", new { id = apps[choice - FirstApp].Id }); break;
            }
        }
    }
}
