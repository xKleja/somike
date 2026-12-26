using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>Says what a repair does and whom it interrupts, before Windows asks for permission.</summary>
public sealed partial class SetupDialog : ContentDialog, INotifyPropertyChanged
{
    private static bool open;

    private SetupDialog() => InitializeComponent();

    public event PropertyChangedEventHandler? PropertyChanged;

    public Preflight? Check { get; private set; }

    /// <summary>Asks, then starts the repair. The result arrives as EngineClient.SetupFinished.</summary>
    public static async Task RepairAsync(XamlRoot root)
    {
        if (open) return;
        open = true;
        var engine = App.Current.Engine;
        SetupDialog dialog = new() { XamlRoot = root };
        try
        {
            engine.PreflightReceived += dialog.Show;
            engine.Send("setup.check");
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) engine.Send("setup");
        }
        finally
        {
            engine.PreflightReceived -= dialog.Show;
            open = false;
        }
    }

    private void Show(Preflight check)
    {
        Check = check;
        PropertyChanged?.Invoke(this, new(nameof(Check)));
    }

    private Visibility HasChanges(Preflight? check) => SetupText.Changes(check).Length > 0 ? Visibility.Visible : Visibility.Collapsed;
}
