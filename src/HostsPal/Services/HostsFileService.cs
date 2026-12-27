using System.Text;
using HostsPal.Infrastructure;

namespace HostsPal.Services;

/// <summary>Reads and writes the Windows hosts file.</summary>
public static class HostsFileService
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static bool Exists => File.Exists(AppPaths.HostsPath);

    public static string ReadText()
    {
        if (!Exists) return "";
        using var fs = new FileStream(AppPaths.HostsPath, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    public static IReadOnlyList<string> ReadLines() =>
        ReadText().Replace("\r\n", "\n").Split('\n');

    public static bool IsReadOnly =>
        Exists && File.GetAttributes(AppPaths.HostsPath).HasFlag(FileAttributes.ReadOnly);

    public static void WriteText(string content, bool setReadOnly, Action<int>? onLockWait = null) =>
        WriteBytes(Utf8NoBom.GetBytes(content), setReadOnly, onLockWait);

    /// <summary>Longest wait for another process to release the file.</summary>
    public const int MaxLockWaitSeconds = 180;

    /// <summary>
    /// Writes the hosts file; the caller makes the backup. The file is overwritten in place and then cut:
    /// truncating first makes the DNS client load it twice, replacing it even three times.
    /// The DNS client and virus scanners lock the file for a while, so sharing violations are retried.
    /// </summary>
    /// <param name="onLockWait">Called with the elapsed seconds while waiting.</param>
    public static void WriteBytes(byte[] data, bool setReadOnly, Action<int>? onLockWait = null)
    {
        var path = AppPaths.HostsPath;
        if (File.Exists(path))
        {
            var attr = File.GetAttributes(path);
            if (attr.HasFlag(FileAttributes.ReadOnly))
                File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
                {
                    fs.Write(data, 0, data.Length);
                    fs.SetLength(data.Length);
                    fs.Flush(true);
                }
                if (attempt > 1) Logger.Info($"hosts file written after waiting {sw.Elapsed.TotalSeconds:0} s for it to be released.");
                break;
            }
            catch (IOException ex) when (IsLocked(ex) && sw.Elapsed.TotalSeconds < MaxLockWaitSeconds)
            {
                if (attempt == 1) Logger.Warn("hosts file is in use by another process (usually the Windows DNS client loading it) – waiting …");
                onLockWait?.Invoke((int)sw.Elapsed.TotalSeconds);
                Thread.Sleep(Math.Min(250 * attempt, 1000));
            }
        }

        if (setReadOnly)
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
    }

    /// <summary>ERROR_SHARING_VIOLATION or ERROR_LOCK_VIOLATION.</summary>
    private static bool IsLocked(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33;

    /// <summary>The Windows default hosts file.</summary>
    public const string WindowsDefault =
        "# Copyright (c) 1993-2009 Microsoft Corp.\r\n" +
        "#\r\n" +
        "# This is a sample HOSTS file used by Microsoft TCP/IP for Windows.\r\n" +
        "#\r\n" +
        "# This file contains the mappings of IP addresses to host names. Each\r\n" +
        "# entry should be kept on an individual line. The IP address should\r\n" +
        "# be placed in the first column followed by the corresponding host name.\r\n" +
        "# The IP address and the host name should be separated by at least one\r\n" +
        "# space.\r\n" +
        "#\r\n" +
        "# Additionally, comments (such as these) may be inserted on individual\r\n" +
        "# lines or following the machine name denoted by a '#' symbol.\r\n" +
        "#\r\n" +
        "# For example:\r\n" +
        "#\r\n" +
        "#      102.54.94.97     rhino.acme.com          # source server\r\n" +
        "#       38.25.63.10     x.acme.com              # x client host\r\n" +
        "\r\n" +
        "# localhost name resolution is handled within DNS itself.\r\n" +
        "#\t127.0.0.1       localhost\r\n" +
        "#\t::1             localhost\r\n";
}
