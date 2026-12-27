using HostsPal.Infrastructure;
using HostsPal.Models;

namespace HostsPal.Services;

public sealed class ApplyResult
{
    public required MergeStats Stats { get; init; }
    public string? BackupFile { get; init; }
    public bool DnsFlushed { get; init; }
    /// <summary>The hosts file was already up to date and was not written.</summary>
    public bool Unchanged { get; init; }
    public long Bytes { get; init; }

    /// <summary>Localized summary for the status bar.</summary>
    public string Summary =>
        (Stats.Paused
            ? Loc.T("Apply.SummaryPaused", Stats.OwnActive)
            : Loc.T("Apply.Summary", Stats.OwnActive, Stats.RemoteHosts, Stats.SourcesUsed, Stats.Duplicates, Stats.Whitelisted)) +
        (DnsFlushed ? Loc.T("Apply.DnsFlushed") : "");

    /// <summary>English summary for the log.</summary>
    public string LogSummary =>
        (Stats.Paused ? "PROTECTION OFF (blocklists paused), " : "") +
        $"{Stats.OwnActive:N0} own active, {Stats.RemoteHosts:N0} remote hosts from {Stats.SourcesUsed} source(s), " +
        $"{Stats.Duplicates:N0} duplicates removed, {Stats.Whitelisted:N0} whitelisted, {Stats.ForeignLines} foreign line(s) kept" +
        (DnsFlushed ? ", DNS cache flushed" : "");
}

/// <summary>Merge → backup → write, for the UI and silent mode.</summary>
public static class HostsApplier
{
    // Lines that change on every build: timestamp and probe
    private static readonly string[] VolatileMarkers =
        { HostsMerger.GeneratedBy, "generiert von HostsPal", "generiert von Horst", HostsMerger.ProbeDomain };

    /// <param name="onLockWait">Called with the elapsed seconds while the file is locked.</param>
    public static ApplyResult Apply(AppConfig cfg, bool skipIfUnchanged = false, Action<int>? onLockWait = null)
    {
        var (content, stats) = HostsMerger.Build(cfg, HostsFileService.ReadLines());
        var settings = cfg.Settings;

        // Silent mode: no write and no backup if nothing changed
        if (skipIfUnchanged && HostsFileService.Exists &&
            StripTimestamp(HostsFileService.ReadText()) == StripTimestamp(content))
        {
            Logger.Info("hosts file already up to date – not rewritten.");
            return new ApplyResult { Stats = stats, Unchanged = true, Bytes = content.Length };
        }

        var backup = BackupService.CreateBackup(settings.MaxBackups);
        HostsFileService.WriteText(content, settings.SetReadOnly, onLockWait);

        bool flushed = settings.FlushDns && DnsCache.Flush();
        settings.LastApplied = DateTime.Now;

        var result = new ApplyResult
        {
            Stats = stats,
            BackupFile = backup,
            DnsFlushed = flushed,
            Bytes = content.Length
        };
        Logger.Info("hosts written: " + result.LogSummary);
        return result;
    }

    /// <summary>Removes timestamp and probe for the comparison.</summary>
    private static string StripTimestamp(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n')
            .Where(l => !VolatileMarkers.Any(m => l.Contains(m, StringComparison.Ordinal)));
        return string.Join('\n', lines).TrimEnd();
    }

    public static void RestoreWindowsDefault(AppSettings settings)
    {
        BackupService.CreateBackup(settings.MaxBackups);
        HostsFileService.WriteText(HostsFileService.WindowsDefault, settings.SetReadOnly);
        if (settings.FlushDns) DnsCache.Flush();
        Logger.Info("hosts file reset to the Windows default");
    }
}
