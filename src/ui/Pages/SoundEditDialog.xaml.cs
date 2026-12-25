using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>
/// Name, volume and hotkey of one sound. The volume is applied while the dialog is open, so that it can be
/// heard, and put back on Cancel; the rest is sent on Save.
/// </summary>
public sealed partial class SoundEditDialog : ContentDialog
{
    private static EngineClient Engine => App.Current.Engine;
    private readonly Sound sound;
    private Hotkey hotkey;
    private double sentVolume;

    public SoundEditDialog(Sound sound)
    {
        this.sound = sound;
        hotkey = sound.Hotkey;
        sentVolume = sound.Volume;
        InitializeComponent();
        NameBox.MaxLength = SoundText.MaxNameLength;
        NameBox.Text = sound.Name;
        NameBox.Loaded += (_, _) => NameBox.SelectAll();
        VolumeSlider.Value = sound.Volume * 100;
        ShowVolume();
        Recorder.Label = $"Hotkey for {sound.Name}";
        Recorder.UsedBy = key => SoundHotkeys.UsedBy(key, sound.Id);
        Recorder.Show(sound.Hotkey, sound.HotkeyFailed);
        Recorder.Changed += key => hotkey = key;
        if (sound.Credit is not { } credit) return;
        Credit.Visibility = Visibility.Visible;
        CreditText.Text = SoundText.Join(credit.Title, credit.Creator, SoundText.License(credit.License));
        CreditLink.Content = $"Open on {SoundText.SourceOf(credit.Url)}";
        CreditLink.Visibility = credit.Url.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e) => IsPrimaryButtonEnabled = NameBox.Text.Trim().Length > 0;

    private void OnVolumeChanged(object sender, RangeBaseValueChangedEventArgs e) => ShowVolume();
    private void ShowVolume() => VolumeText.Text = $"{VolumeSlider.Value:0}%";

    private void OnTest(object sender, RoutedEventArgs e)
    {
        SendVolume(VolumeSlider.Value / 100);
        Engine.Send("sb.test", new { id = sound.Id });
    }

    private void OnCreditLink(object sender, RoutedEventArgs e) => Engine.Send("sb.openLink", new { url = sound.Credit!.Url });

    private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        Recorder.StopRecording();
        if (args.Result != ContentDialogResult.Primary) { SendVolume(sound.Volume); return; }
        SendVolume(VolumeSlider.Value / 100);
        var name = NameBox.Text.Trim();
        if (name != sound.Name) Engine.Send("sb.rename", new { id = sound.Id, value = name });
        if (hotkey.Vk != sound.Hotkey.Vk || hotkey.Mods != sound.Hotkey.Mods)
            Engine.Send("sb.hotkey", new { id = sound.Id, vk = hotkey.Vk, mods = hotkey.Mods, label = hotkey.Label });
    }

    private void SendVolume(double volume)
    {
        if (Math.Abs(volume - sentVolume) < 0.001) return;
        sentVolume = volume;
        Engine.Send("sb.volume", new { id = sound.Id, value = volume });
    }
}
