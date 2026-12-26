using System;
using System.IO;

namespace Somike.Services;

/// <summary>The licence texts that ship next to Somike.exe.</summary>
internal static class Licenses
{
    public const string ProjectUrl = "https://github.com/xKleja/somike";
    public const string OriginalUrl = "https://github.com/Eric-MR/somike";
    public const string NoticesUrl = ProjectUrl + "/blob/main/THIRD-PARTY-NOTICES.md";

    public static string? ReadNotices() => Read("THIRD-PARTY-NOTICES.md");
    public static string? ReadLicense() => Read("LICENSE") ?? Read("LICENSE.txt");

    private static string? Read(string name)
    {
        try { return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
