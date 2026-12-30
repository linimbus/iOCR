// iOCR - lightweight diagnostic logging under %LOCALAPPDATA%\iOCR\logs.
using System.IO;
using System.Text;

namespace iOCR.App;

/// <summary>Thread-safe best-effort file logger. Logging must never throw into callers.</summary>
public static class AppLog
{
    private static readonly object Gate = new();
    private static string? _filePath;
    private static StreamWriter? _writer;

    public static string Directory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iOCR", "logs");

    public static string CurrentFile
    {
        get { lock (Gate) return _filePath ?? string.Empty; }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message) => Write("ERROR", message);

    public static void Exception(string message, Exception ex) =>
        Write("ERROR", message + Environment.NewLine + ex);

    private static void Write(string level, string message)
    {
        lock (Gate)
        {
            try
            {
                if (_writer == null)
                {
                    System.IO.Directory.CreateDirectory(Directory);
                    string name = $"iOCR-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log";
                    _filePath = Path.Combine(Directory, name);
                    var stream = new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                }

                _writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}");
            }
            catch
            {
                // Logging is optional; never disrupt the service.
            }
        }
    }
}
