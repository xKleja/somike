using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml.Controls;
using Somike.Engine;
using Somike.Services;

namespace Somike.Pages;

/// <summary>The microphone choice, for Home and the setup screen. Follows the engine by itself.</summary>
public sealed partial class SetupMicPicker : UserControl
{
    private static EngineClient Engine => App.Current.Engine;
    private IReadOnlyList<Mic> mics = [];
    private bool applying;

    public SetupMicPicker()
    {
        InitializeComponent();
        Loaded += (_, _) => { StatusFeed.Current.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => StatusFeed.Current.Changed -= Refresh;
    }

    private void Refresh()
    {
        var state = StatusFeed.Current.State;
        applying = true;
        // A new list closes an open drop-down, so only when something changed.
        if (!mics.SequenceEqual(state.Mics)) Picker.ItemsSource = mics = state.Mics;
        // Nothing selected when the chosen one was unplugged: showing another would be wrong.
        var chosen = mics.FirstOrDefault(m => m.Id == state.MicId);
        if (!Equals(Picker.SelectedItem, chosen)) Picker.SelectedItem = chosen;
        Picker.IsEnabled = mics.Count > 0 && !state.Setup.Busy;
        applying = false;
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (applying || Picker.SelectedItem is not Mic mic || mic.Id == Engine.State.MicId) return;
        StatusFeed.Current.Expect(Expected.Anything);
        Engine.Send("selectMic", new { id = mic.Id });
    }
}
