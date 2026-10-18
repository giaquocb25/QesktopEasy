using System.Diagnostics;
using System.Text;

namespace SimpleFences.Core.Diagnostics;

/// <summary>
/// Small local diagnostic log with a hard size cap (simplefences.log + 3 rolled files of ~1 MB).
/// Nothing is ever sent anywhere.
/// </summary>
public static class Log
{
    private const long MaxBytes = 1_000_000;
    private const int KeepFiles = 3;
    private static readonly object Gate = new();
    private static string? s_path;

    public static string? FilePath => s_path;

    public static void Configure(string directory)
    {
        Directory.CreateDirectory(directory);
        lock (Gate)
        {
            s_path = Path.Combine(directory, "qesktopeasy.log");
        }
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? exception = null) => Write("WARN", message, exception);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        var line = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
            .Append(" [").Append(level).Append("] [t").Append(Environment.CurrentManagedThreadId).Append("] ")
            .Append(message);
        if (exception is not null)
        {
            line.AppendLine().Append(exception);
        }

        line.AppendLine();

        lock (Gate)
        {
            Debug.Write(line.ToString());
            if (s_path is null)
            {
                return;
            }

            try
            {
                RollIfNeeded(s_path);
                File.AppendAllText(s_path, line.ToString(), Encoding.UTF8);
            }
            catch (IOException)
            {
                // Logging must never break the app.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void RollIfNeeded(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < MaxBytes)
        {
            return;
        }

        for (int i = KeepFiles; i >= 1; i--)
        {
            string source = i == 1 ? path : $"{path}.{i - 1}";
            string target = $"{path}.{i}";
            if (!File.Exists(source))
            {
                continue;
            }

            File.Move(source, target, overwrite: true);
        }
    }
}
