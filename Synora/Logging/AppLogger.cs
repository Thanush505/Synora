using System.Diagnostics;
using System.Text;
using Synora.Configuration;
using Windows.Storage;

namespace Synora.Logging;

/// <summary>
/// Lightweight, privacy-safe application logger writing diagnostic events to local storage.
/// </summary>
public sealed class AppLogger
{
    private readonly Lock _syncLock = new();

    public string LogFilePath { get; }

    public AppLogger(string? logFilePath = null)
    {
        if (string.IsNullOrWhiteSpace(logFilePath))
        {
            string logDirectory = ResolveLogDirectory();
            Directory.CreateDirectory(logDirectory);
            LogFilePath = Path.Combine(logDirectory, "synora.log");
        }
        else
        {
            string? directory = Path.GetDirectoryName(logFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            LogFilePath = logFilePath;
        }
    }

    public void Info(string category, string message) =>
        WriteEntry("INFO", category, message);

    public void Warning(string category, string message) =>
        WriteEntry("WARN", category, message);

    public void Error(string category, string message, Exception? exception = null)
    {
        string fullMessage = exception is null
            ? message
            : $"{message} | Exception: {exception.GetType().Name} (0x{exception.HResult:X8}): {exception.Message}";

        WriteEntry("ERROR", category, fullMessage);
    }

    private void WriteEntry(string level, string category, string message)
    {
        string timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz");
        string line = $"[{timestamp}] [{level}] [{category}] {message}";

        Debug.WriteLine(line);

        try
        {
            lock (_syncLock)
            {
                File.AppendAllText(LogFilePath, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LOGGER_FALLBACK] Failed writing log file: {ex.Message}");
        }
    }

    private static string ResolveLogDirectory()
    {
        if (AppMetadata.HasPackageIdentity())
        {
            try
            {
                return Path.Combine(ApplicationData.Current.LocalFolder.Path, "logs");
            }
            catch
            {
                // Fall back to LocalApplicationData if LocalFolder is unavailable during early init.
            }
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Synora", "logs");
    }
}
