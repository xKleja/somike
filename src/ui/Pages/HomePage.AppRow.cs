using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Somike.Engine;

namespace Somike.Pages;

/// <summary>One line of the app list. Changes in place, so selection and keyboard focus stay.</summary>
public sealed partial class AppRow(AudioApp app) : ObservableObject
{
    public string Id => App.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    public partial AudioApp App { get; set; } = app;

    public string Status => App switch
    {
        { System: true } => "Everything you hear",
        { Active: true } => "Playing",
        { Running: true } => "Quiet",
        _ => "Not running",
    };

    /// <summary>What screen readers say.</summary>
    public override string ToString() => $"{App.Name}, {Status}";

    /// <summary>
    /// Applies the engine's list. Rows never move: the engine sorts playing apps first, and a row that jumps
    /// away under the pointer is worse than a slightly stale order. New apps join above "All system audio".
    /// </summary>
    public static void Update(ObservableCollection<AppRow> rows, IReadOnlyList<AudioApp> apps)
    {
        for (var i = rows.Count - 1; i >= 0; i--)
            if (apps.All(a => a.Id != rows[i].Id)) rows.RemoveAt(i);
        foreach (var app in apps)
        {
            if (rows.FirstOrDefault(r => r.Id == app.Id) is { } row) row.App = app;
            else rows.Insert(!app.System && rows.Count > 0 && rows[^1].App.System ? rows.Count - 1 : rows.Count, new(app));
        }
    }
}
