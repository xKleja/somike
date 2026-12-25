using System;
using System.IO;

namespace Somike.Services;

/// <summary>%LOCALAPPDATA%\Somike\crash.log: the last crashes, for bug reports. Stays on this PC.</summary>
internal static class CrashLog
{
    private const long MaxBytes = 256 * 1024;

    /// <summary>Demo runs use a temporary folder, so they never touch the user's files.</summary>
    public static string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Somike");

    public static void Write(Exception? exception, string message)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var file = new FileInfo(Path.Combine(Folder, "crash.log"));
            if (file.Exists && file.Length > MaxBytes) file.Delete();
            File.AppendAllText(file.FullName, $"{DateTimeOffset.Now:u} {message}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
