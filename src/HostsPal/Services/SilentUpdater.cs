using System.Diagnostics;
using HostsPal.Infrastructure;
using HostsPal.Models;

namespace HostsPal.Services;

/// <summary>
/// --silent-update: updates all active sources and the hosts file without a window.
/// Exits right away if no sync is due (see <see cref="SyncSchedule"/>). Without a connection the
/// cached lists stay active.
/// Exit codes: 0 = OK or not due, 1 = error, 2 = no administrator rights, 3 = no connection.
/// </summary>
public static class SilentUpdater
{
    private static readonly TimeSpan[] RetryDelays =
    {
        TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)
    };

    public static int Run(bool force) => RunAsync(force).GetAwaiter().GetResult();

    private static async Task<int> RunAsync(bool force)
    {
        try
        {
            var cfg = ConfigService.Load(out bool isNew);
            var settings = cfg.Settings;

            // End a pause that is over, also when the tray instance is not running
            bool resumed = settings.PauseIsOver(DateTime.Now);
            if (resumed)
            {
                settings.BlockingEnabled = true;
                settings.BlockingPausedUntil = null;
                settings.BlockingPausedAt = null;
                Logger.Info("Protection switched on again (pause over or Windows restarted).");
            }

            // Not due → exit quietly (the task fires every hour).
            if (!force && !isNew && !SyncSchedule.IsDue(settings, DateTime.Now))
            {
                if (!resumed) return 0;
                // only write the blocklists back from the cache – no download
                if (!AppPaths.IsCustomHostsPath && !Admin.IsAdministrator()) return 2;
                HostsApplier.Apply(cfg, skipIfUnchanged: true);
                ConfigService.Update(c =>
                {
                    c.Settings.BlockingEnabled = true;
                    c.Settings.BlockingPausedUntil = null;
                    c.Settings.BlockingPausedAt = null;
                    c.Settings.LastApplied = settings.LastApplied;
                });
                return 0;
            }

            var sw = Stopwatch.StartNew();
            Logger.Info($"Sync started (HostsPal {AppState.Version}{(force ? ", manual" : "")}, " +
                        $"data: {AppPaths.DataDir}, hosts: {AppPaths.HostsPath})");

            if (!AppPaths.IsCustomHostsPath && !Admin.IsAdministrator())
            {
                Logger.Error("Aborted: no administrator rights. Run the task with highest privileges.");
                return 2;
            }

            if (isNew)
            {
                // First run: keep the existing entries
                cfg.Entries = HostsParser.ParseOwnEntries(HostsFileService.ReadLines());
                Logger.Warn($"No config.json found – using defaults, {cfg.Entries.Count} entries imported from the hosts file.");
            }

            var active = cfg.Sources.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Url)).ToList();
            bool online = await NetworkCheck.WaitForInternetAsync(active.Select(s => s.Url), settings.NetworkWaitSeconds, Logger.Info);

            int ok = 0;
            if (active.Count > 0)
            {
                using var updater = new SourceUpdater(settings.HttpTimeoutSeconds);
                // Without a connection no long retry loops – one attempt, then cache.
                var delays = online ? RetryDelays : Array.Empty<TimeSpan>();
                var results = await Task.WhenAll(active.Select(async s =>
                    (Source: s, Ok: await updater.UpdateWithRetryAsync(s, delays, Logger.Info))));

                foreach (var (s, success) in results)
                {
                    if (success) Logger.Info($"  OK     {s.Name}: {s.EntryCount:N0} hosts (HTTP {s.HttpStatus})");
                    else Logger.Warn($"  FAILED {s.Name}: {s.StatusText} – using cached list");
                }
                ok = results.Count(r => r.Ok);
            }

            bool reachable = active.Count == 0 || ok > 0;
            var result = HostsApplier.Apply(cfg, skipIfUnchanged: true);
            if (result.Stats.SourcesWithoutCache.Count > 0)
                Logger.Warn("Skipped (no data yet): " + string.Join(", ", result.Stats.SourcesWithoutCache));
            if (result.Stats.IsLarge)
                Logger.Warn($"Very large hosts file ({result.Stats.RemoteHosts:N0} entries) – may slow down DNS resolution.");

            // No name resolution until Windows has loaded the file
            if (!result.Unchanged && !AppPaths.IsCustomHostsPath)
            {
                var load = await DnsLoadMonitor.MeasureAsync(result.Stats.ProbeHost);
                if (!result.Stats.Paused) // the file without blocklists says nothing about the real load time
                    cfg.Settings.RecordDnsLoad(load, result.Stats.TotalNames, DnsLoadMonitor.MaxSeconds);
                Logger.Info(load is double secs
                    ? $"Windows DNS client loaded the hosts file in {secs:0.0} s ({result.Stats.TotalNames:N0} names, {result.Stats.BlockAddresses:N0} blocking address(es))."
                    : $"Windows DNS client did not finish loading the hosts file within {DnsLoadMonitor.MaxSeconds} s.");
            }

            // Shown in the UI → localized
            var summary = !reachable
                ? Loc.T("Sync.ResultOffline")
                : Loc.T("Sync.Result", ok, active.Count,
                    result.Unchanged ? Loc.T("Sync.HostsUnchanged") : Loc.T("Sync.HostsWritten", result.Stats.RemoteHosts));

            SaveResult(cfg, isNew, reachable, summary, resumed);
            Logger.Info($"Sync finished after {sw.Elapsed.TotalSeconds:0} s: {ok}/{active.Count} sources updated, " +
                        (result.Unchanged ? "hosts unchanged." : $"hosts written ({result.Stats.RemoteHosts:N0} remote hosts)."));

            if (online) await TryAutoUpdateAsync(settings);
            return reachable ? 0 : 3;
        }
        catch (Exception ex)
        {
            Logger.Error("Sync failed: " + ex);
            TrySaveFailure(ex.Message);
            return 1;
        }
    }

    /// <summary>Installs new versions if enabled, at most every 20 h.</summary>
    private static async Task TryAutoUpdateAsync(AppSettings settings)
    {
        if (!settings.AutoInstallUpdates || string.IsNullOrWhiteSpace(settings.UpdateFeedUrl)) return;
        if (settings.LastUpdateCheck is DateTime last && DateTime.Now - last < TimeSpan.FromHours(20)) return;
        try
        {
            var info = await UpdateService.CheckAsync(settings.UpdateFeedUrl);
            ConfigService.Update(c => c.Settings.LastUpdateCheck = DateTime.Now);
            if (info == null) return;
            var file = await UpdateService.DownloadAsync(info);
            UpdateService.Apply(file, info.Version);
        }
        catch (Exception ex)
        {
            Logger.Warn("Automatic program update failed: " + ex.Message);
        }
    }

    /// <summary>Saves only the results of this run, so changes made in the UI are kept.</summary>
    private static void SaveResult(AppConfig cfg, bool isNew, bool reachable, string summary, bool resumed)
    {
        var now = DateTime.Now;
        void Apply(AppConfig target)
        {
            foreach (var src in cfg.Sources)
            {
                var t = target.Sources.FirstOrDefault(x => x.Id == src.Id);
                if (t != null) ConfigService.CopySourceStatus(src, t);
            }
            target.Settings.LastApplied = cfg.Settings.LastApplied;
            if (resumed)
            {
                target.Settings.BlockingEnabled = true;
                target.Settings.BlockingPausedUntil = null;
                target.Settings.BlockingPausedAt = null;
            }
            ConfigService.CopyDnsLoad(cfg.Settings, target.Settings);
            target.Settings.LastSyncRun = now;
            target.Settings.LastSyncResult = summary;
            if (reachable) target.Settings.LastSyncSuccess = now;
        }

        if (isNew)
        {
            Apply(cfg);
            ConfigService.Save(cfg);
        }
        else
        {
            ConfigService.Update(Apply);
        }
    }

    private static void TrySaveFailure(string message)
    {
        try
        {
            if (!File.Exists(AppPaths.ConfigFile)) return;
            ConfigService.Update(c =>
            {
                c.Settings.LastSyncRun = DateTime.Now;
                c.Settings.LastSyncResult = Loc.T("Sync.Error", message);
            });
        }
        catch { /* ignore */ }
    }
}
