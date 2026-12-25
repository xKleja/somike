using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Somike.Pages;

internal static class SoundDialogs
{
    private static bool open;

    /// <summary>Shows the dialog over the page in the page's theme. Only one dialog can be open: a second one is ignored.</summary>
    public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog, FrameworkElement page)
    {
        if (open || page.XamlRoot is null) return ContentDialogResult.None;
        open = true;
        try
        {
            dialog.XamlRoot = page.XamlRoot;
            dialog.RequestedTheme = page.ActualTheme;
            dialog.Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"];
            return await dialog.ShowAsync();
        }
        finally { open = false; }
    }

    public static async Task<bool> ConfirmAsync(FrameworkElement page, string title, string text, string action) =>
        await ShowAsync(new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        }, page) == ContentDialogResult.Primary;
}
