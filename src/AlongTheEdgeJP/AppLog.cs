using System.Globalization;
using System.Text;

namespace AlongTheEdgeJP;

/// <summary>
/// Plain text log in %LOCALAPPDATA%\AlongTheEdgeJP\logs (useful when users report problems).
/// The user's profile folder is written as %USERPROFILE%, so that the user name does not end up in pasted logs.
/// </summary>
internal static class AppLog
{
    /// <summary>The log file as shown to the user (without the user name).</summary>
    public const string DisplayPath = @"%LOCALAPPDATA%\AlongTheEdgeJP\logs\patcher.log";

    private const long MaxSize = 1024 * 1024;

    private static readonly object Gate = new();

    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');

    public static string Directory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlongTheEdgeJP", "logs");

    public static string FilePath => Path.Combine(Directory, "patcher.log");

    public static void Write(string message)
    {
        // Invariant culture: with the Japanese calendar selected in Windows, "yyyy" would give the era year (08 for 2026).
        var time = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var line = $"{time} {Mask(message)}{Environment.NewLine}";
        lock (Gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                Rotate();
                File.AppendAllText(FilePath, line, Encoding.UTF8);
            }
            catch (Exception)
            {
                // Logging must never break the patcher.
            }
        }
    }

    /// <summary>Replaces the user's profile folder (C:\Users\name) with %USERPROFILE%.</summary>
    internal static string Mask(string text) =>
        Profile.Length > 3 ? text.Replace(Profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase) : text;

    private static void Rotate()
    {
        try
        {
            var info = new FileInfo(FilePath);
            if (info.Exists && info.Length > MaxSize)
            {
                File.Move(FilePath, Path.Combine(Directory, "patcher.old.log"), overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The old log is in use or read-only: keep appending to the current file rather than losing the lines.
        }
    }
}
