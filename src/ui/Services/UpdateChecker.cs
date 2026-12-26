using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Somike.Services;

/// <summary>
/// Asks GitHub whether there is a newer release. Never downloads or runs anything: the user gets the
/// release page in the browser. UI thread only.
/// </summary>
public sealed partial class UpdateChecker(AppPreferences preferences, Func<CancellationToken, Task<string?>> fetch) : ObservableObject
{
    private const string Endpoint = "https://api.github.com/repos/xKleja/somike/releases/latest";
    private const int MaxAnswerBytes = 1024 * 1024;

    private static UpdateChecker? shared;
    public static UpdateChecker Shared => shared ??= new(App.Current.Preferences, App.Current.Options.Demo is { } demo ? _ => DemoAnswer(demo) : FetchAsync);

    public static ReleaseVersion Installed { get; } = ReleaseVersion.Parse(
        typeof(UpdateChecker).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion) ?? new(0, 0, 0);

    [ObservableProperty] public partial bool IsChecking { get; private set; }
    /// <summary>The newer release, once one was found.</summary>
    [ObservableProperty] public partial ReleaseInfo? Available { get; private set; }
    /// <summary>The result of the last check in this session, as a sentence.</summary>
    [ObservableProperty] public partial string Result { get; private set; } = "";

    /// <summary>For the background: does nothing unless the user turned checks on and a day has passed. Quiet on failure.</summary>
    public async Task CheckIfDueAsync()
    {
        if (!preferences.CheckForUpdates || !ReleaseInfo.IsCheckDue(preferences.LastUpdateCheck, DateTimeOffset.Now)) return;
        await CheckAsync(quiet: true);
    }

    public Task CheckNowAsync() => CheckAsync(quiet: false);

    private async Task CheckAsync(bool quiet)
    {
        if (IsChecking) return;
        IsChecking = true;
        // Before the request, so that a failing network is not asked again and again.
        preferences.LastUpdateCheck = DateTimeOffset.Now;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var answer = await fetch(timeout.Token);
            var release = answer is null ? null : ReleaseInfo.Parse(answer);
            Available = release?.IsNewerThan(Installed) == true ? release : null;
            Result = Available is { } found ? $"Version {found.Version} is available."
                : release is not null ? "You have the newest version."
                : quiet ? ""
                : answer is null ? "No version has been released on GitHub yet."
                : "GitHub sent an answer Somike doesn't understand.";
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            if (!quiet) Result = e is HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests }
                ? "GitHub is busy. Try again in an hour."
                : "Couldn't reach GitHub. Check your internet connection.";
        }
        finally { IsChecking = false; }
    }

    /// <returns>The JSON, or null when nothing has been released yet.</returns>
    private static async Task<string?> FetchAsync(CancellationToken cancel)
    {
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false }) { MaxResponseContentBufferSize = MaxAnswerBytes };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Somike", Installed.ToString()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await client.GetAsync(Endpoint, cancel);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancel);
    }

    private static async Task<string?> DemoAnswer(string scenario)
    {
        await Task.Delay(300);
        return scenario switch
        {
            "update" => """{"tag_name":"v9.1.0","html_url":"https://github.com/xKleja/somike/releases/tag/v9.1.0"}""",
            "offline" => throw new HttpRequestException("demo"),
            _ => null,
        };
    }
}
