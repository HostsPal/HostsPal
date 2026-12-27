using System.Globalization;
using HostsPal.Infrastructure;

namespace HostsPal.Services;

public sealed record BackupInfo(string FullPath, string FileName, DateTime Created, long Size)
{
    public string SizeText => Size switch
    {
        < 1024 => $"{Size} B",
        < 1024 * 1024 => $"{Size / 1024.0:0.#} KB",
        _ => $"{Size / 1024.0 / 1024.0:0.##} MB"
    };
}

/// <summary>Backups of the hosts file: backups\hosts_YYYY-MM-DD_HH-mm-ss.bak.</summary>
public static class BackupService
{
    private const string TimeFormat = "yyyy-MM-dd_HH-mm-ss";

    /// <summary>Backs up the hosts file; returns the path, or null if there is no hosts file.</summary>
    public static string? CreateBackup(int maxBackups)
    {
        var hosts = AppPaths.HostsPath;
        if (!File.Exists(hosts)) return null;

        Directory.CreateDirectory(AppPaths.BackupDir);
        var stamp = DateTime.Now.ToString(TimeFormat, CultureInfo.InvariantCulture);
        var path = Path.Combine(AppPaths.BackupDir, $"hosts_{stamp}.bak");
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(AppPaths.BackupDir, $"hosts_{stamp}_{i}.bak");

        File.Copy(hosts, path);
        // a read-only copy could not be deleted later
        File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
        Prune(maxBackups);
        return path;
    }

    public static List<BackupInfo> List()
    {
        if (!Directory.Exists(AppPaths.BackupDir)) return new();
        return new DirectoryInfo(AppPaths.BackupDir)
            .EnumerateFiles("hosts_*.bak")
            .Select(f => new BackupInfo(f.FullName, f.Name, ParseDate(f), f.Length))
            .OrderByDescending(b => b.Created)
            .ThenByDescending(b => b.FileName, StringComparer.Ordinal)
            .ToList();
    }

    private static DateTime ParseDate(FileInfo f)
    {
        var name = Path.GetFileNameWithoutExtension(f.Name);
        if (name.Length >= 6 + TimeFormat.Length &&
            DateTime.TryParseExact(name.Substring(6, TimeFormat.Length), TimeFormat,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt;
        return f.LastWriteTime;
    }

    public static void Prune(int maxBackups)
    {
        if (maxBackups <= 0) return;
        foreach (var old in List().Skip(maxBackups))
        {
            try { File.Delete(old.FullPath); }
            catch (Exception ex) { Logger.Warn($"Could not delete backup {old.FileName}: {ex.Message}"); }
        }
    }

    /// <summary>Restores a backup; the current hosts file is backed up first.</summary>
    public static string? Restore(BackupInfo backup, int maxBackups, bool setReadOnly)
    {
        var data = File.ReadAllBytes(backup.FullPath);  // read first, Prune could remove it
        var safety = CreateBackup(maxBackups);
        HostsFileService.WriteBytes(data, setReadOnly);
        Logger.Info($"Backup restored: {backup.FileName}");
        return safety;
    }

    public static void Delete(BackupInfo backup) => File.Delete(backup.FullPath);
}
