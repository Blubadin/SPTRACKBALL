using System.Globalization;

namespace Sptb.Desktop.Projection;

/// <summary>
/// The application log of the pitch position calculation: one text file, <c>%LOCALAPPDATA%\SPTRACKBALL\logs\pitch-projection.log</c>, that gets the details of a failure (the status line only says "failed").
/// Writing never throws (a log that cannot be written must not make the failure worse) and the file is restarted when it grows past 512 KiB.
/// </summary>
internal static class ProjectionLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();

    /// <summary>Gets the path of the log file.</summary>
    internal static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SPTRACKBALL", "logs", "pitch-projection.log");

    /// <summary>Appends one entry (with the time, UTC).</summary>
    /// <param name="message">The text.</param>
    internal static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                if (File.Exists(Path) && new FileInfo(Path).Length > MaxBytes)
                {
                    File.Delete(Path);
                }

                File.AppendAllText(Path, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) + " " + message + Environment.NewLine);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine("ProjectionLog: " + error.Message);
        }
    }
}
