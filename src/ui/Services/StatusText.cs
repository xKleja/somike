using Somike.Engine;
using Somike.Pages;

namespace Somike.Services;

/// <summary>Placeholder with the agreed signature until the real file is merged: the sentences of Home.</summary>
internal static class StatusText
{
    public static string Title(EngineState s) => HomeView.From(s).Title;
    public static string Detail(EngineState s) => HomeView.From(s).Detail;
}
