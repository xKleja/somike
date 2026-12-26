using System;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Somike.Tray;

/// <summary>Tab goes on from one panel of the flyout to the other, although they are two windows.</summary>
internal static class PanelFocus
{
    /// <summary><paramref name="leave"/> gets true for Shift+Tab. It returns false to stay in this panel.</summary>
    public static void Link(UIElement panel, Func<bool, bool> leave) => panel.PreviewKeyDown += (_, e) =>
    {
        if (e.Key != VirtualKey.Tab) return;
        var back = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        var last = back ? FocusManager.FindFirstFocusableElement(panel) : FocusManager.FindLastFocusableElement(panel);
        if (ReferenceEquals(FocusManager.GetFocusedElement(panel.XamlRoot), last)) e.Handled = leave(back);
    };

    public static void Enter(Window window, UIElement panel, bool back)
    {
        Native.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
        ((back ? FocusManager.FindLastFocusableElement(panel) : FocusManager.FindFirstFocusableElement(panel)) as Control)?.Focus(FocusState.Keyboard);
    }
}
