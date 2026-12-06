using System.Diagnostics;
using System.IO;
using System.Text;

namespace AirQLive.Services;

/// <summary>Best-effort diagnostics which must never raise another application error.</summary>
public static class AppErrorLog
{
    private const long MaximumBytes = 1024 * 1024;
    private const int ArchiveCount = 3;
    private static readonly object Sync = new();

    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AirQLive", "Logs", "errors.log");

    public static void Write(Exception exception, string context)
        => WriteTo(LogPath, exception, context);

    internal static void WriteTo(string logPath, Exception exception, string context)
    {
        try
        {
            var details = exception.ToString();
            if (details.Length > 65536) details = details[..65536] + "\n[gekürzt]";
            var entry = $"[{DateTimeOffset.Now:O}] {context}\n" +
                $"Version: {typeof(AppErrorLog).Assembly.GetName().Version}; PID: {Environment.ProcessId}; " +
                $"Thread: {Environment.CurrentManagedThreadId}; .NET: {Environment.Version}\n{details}\n\n";
            lock (Sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
                if (File.Exists(logPath) && new FileInfo(logPath).Length + Encoding.UTF8.GetByteCount(entry) > MaximumBytes)
                {
                    for (var index = ArchiveCount - 1; index >= 1; index--)
                    {
                        var source = logPath + "." + index;
                        if (File.Exists(source)) File.Move(source, logPath + "." + (index + 1), true);
                    }
                    File.Move(logPath, logPath + ".1", true);
                }
                using var stream = new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.Write(entry);
            }
        }
        catch (Exception logException)
        {
            Debug.WriteLine($"AirQ Live: Fehlerprotokoll nicht verfügbar: {logException.Message}");
        }
    }
}
