using System.Text;

namespace HostsPal.Infrastructure;

/// <summary>File logger (logs\hostspal.log, rotated at 1 MB).</summary>
public static class Logger
{
    private static readonly object Sync = new();
    private const long MaxSize = 1024 * 1024;

    public static string LogFile => Path.Combine(AppPaths.LogDir, "hostspal.log");

    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("WARN ", message);
    public static void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(AppPaths.LogDir);
                var file = LogFile;
                if (File.Exists(file) && new FileInfo(file).Length > MaxSize)
                {
                    File.Copy(file, file + ".1", true);
                    File.Delete(file);
                }
                File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}{Environment.NewLine}",
                    new UTF8Encoding(false));
            }
        }
        catch
        {
            // logging must never break the app
        }
    }
}
