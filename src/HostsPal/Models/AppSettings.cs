using System.Text.Json.Serialization;
using HostsPal.Infrastructure;

namespace HostsPal.Models;

public sealed class AppSettings : ObservableObject
{
    public const string ZeroIp = "0.0.0.0";
    public const string LoopbackIp = "127.0.0.1";

    private string _blockIp = ZeroIp;
    private bool _flushDns;
    private bool _compactMode;
    private int _maxBackups = 5;
    private bool _setReadOnly;
    private int _httpTimeoutSeconds = 30;

    private bool _syncOnStartup = true;
    private int _syncIntervalHours = 24;
    private int _networkWaitSeconds = 300;
    private DateTime? _lastApplied;
    private DateTime? _lastSyncRun;
    private DateTime? _lastSyncSuccess;
    private string? _lastSyncResult;

    public const string DefaultUpdateFeed = "https://www.hostspal.net/download/windows/latest.json";

    /// <summary>Earlier defaults, replaced by the migration.</summary>
    public static readonly string[] OldUpdateFeeds = ["https://hostspal.net/latest.json", "https://www.hostspal.net/latest.json"];

    private string _language = Loc.Auto;
    private string _updateFeedUrl = DefaultUpdateFeed;
    private bool _checkUpdatesOnStart = true;
    private bool _autoInstallUpdates;
    private DateTime? _lastUpdateCheck;

    // --- General ---
    /// <summary>"auto" (Windows display language) or a language code.</summary>
    public string Language { get => _language; set => SetField(ref _language, string.IsNullOrWhiteSpace(value) ? Loc.Auto : value); }

    private string _theme = Infrastructure.Theme.Auto;

    /// <summary>"auto" (as set in Windows), "light" or "dark".</summary>
    public string Theme { get => _theme; set => SetField(ref _theme, Infrastructure.Theme.Normalize(value)); }

    // --- Protection / tray ---
    private bool _blockingEnabled = true;
    private bool _closeToTray = true;

    /// <summary>Off = the remote blocklists are left out of the hosts file; own entries stay active.</summary>
    public bool BlockingEnabled { get => _blockingEnabled; set => SetField(ref _blockingEnabled, value); }

    private DateTime? _blockingPausedUntil;

    /// <summary>End of a timed pause; null = until the next start.</summary>
    public DateTime? BlockingPausedUntil { get => _blockingPausedUntil; set => SetField(ref _blockingPausedUntil, value); }

    /// <summary>When protection was switched off; a restart of Windows ends the pause.</summary>
    public DateTime? BlockingPausedAt { get; set; }

    /// <summary>The pause is over: its time is up, or Windows was restarted.</summary>
    public bool PauseIsOver(DateTime now)
    {
        if (BlockingEnabled) return false;
        if (BlockingPausedUntil is DateTime until && now >= until) return true;
        var bootTime = now - TimeSpan.FromMilliseconds(Environment.TickCount64);
        return BlockingPausedAt is not DateTime at || at < bootTime;
    }

    /// <summary>Closing the window keeps HostsPal in the notification area.</summary>
    public bool CloseToTray { get => _closeToTray; set => SetField(ref _closeToTray, value); }

    /// <summary>The "still running" hint has been shown.</summary>
    public bool TrayHintShown { get; set; }

    // --- Merger ---
    /// <summary>Target address of remote entries (0.0.0.0 or 127.0.0.1).</summary>
    public string BlockIp
    {
        get => _blockIp;
        set
        {
            var v = value == LoopbackIp ? LoopbackIp : ZeroIp;
            if (SetField(ref _blockIp, v))
            {
                OnPropertyChanged(nameof(UseZeroIp));
                OnPropertyChanged(nameof(UseLoopbackIp));
            }
        }
    }

    [JsonIgnore]
    public bool UseZeroIp { get => BlockIp == ZeroIp; set { if (value) BlockIp = ZeroIp; } }

    [JsonIgnore]
    public bool UseLoopbackIp { get => BlockIp == LoopbackIp; set { if (value) BlockIp = LoopbackIp; } }

    private bool _spreadBlockIps = true;

    /// <summary>
    /// Spread remote names over 0.0.x.y instead of 0.0.0.0 only: Windows loads large files up to ~4× faster.
    /// </summary>
    public bool SpreadBlockIps { get => _spreadBlockIps; set => SetField(ref _spreadBlockIps, value); }

    // --- Last load-time measurement ---
    private double? _lastDnsLoadSeconds;
    private int _lastDnsLoadNames;
    private DateTime? _lastDnsLoadTime;
    private bool _lastDnsLoadTimedOut;

    /// <summary>Seconds Windows needed to load the last written hosts file.</summary>
    public double? LastDnsLoadSeconds
    {
        get => _lastDnsLoadSeconds;
        set { if (SetField(ref _lastDnsLoadSeconds, value)) OnPropertyChanged(nameof(LastDnsLoadText)); }
    }

    public int LastDnsLoadNames { get => _lastDnsLoadNames; set => SetField(ref _lastDnsLoadNames, value); }

    public DateTime? LastDnsLoadTime
    {
        get => _lastDnsLoadTime;
        set { if (SetField(ref _lastDnsLoadTime, value)) OnPropertyChanged(nameof(LastDnsLoadText)); }
    }

    public bool LastDnsLoadTimedOut
    {
        get => _lastDnsLoadTimedOut;
        set { if (SetField(ref _lastDnsLoadTimedOut, value)) OnPropertyChanged(nameof(LastDnsLoadText)); }
    }

    [JsonIgnore]
    public string LastDnsLoadText => LastDnsLoadTime is not DateTime t
        ? Loc.T("Settings.DnsLoadNever")
        : LastDnsLoadTimedOut
            ? Loc.T("Settings.DnsLoadTimeout", LastDnsLoadSeconds ?? 0, LastDnsLoadNames, t)
            : Loc.T("Settings.DnsLoadLast", LastDnsLoadSeconds ?? 0, LastDnsLoadNames, t);

    /// <summary>Records a measurement; null = not finished within the time limit.</summary>
    public void RecordDnsLoad(double? seconds, int names, int maxSeconds)
    {
        LastDnsLoadTimedOut = seconds == null;
        LastDnsLoadSeconds = seconds ?? maxSeconds;
        LastDnsLoadNames = names;
        LastDnsLoadTime = DateTime.Now;
    }

    /// <summary>
    /// Flush the DNS cache after writing. Off by default: Windows drops cached answers by itself,
    /// and a flush makes it load the whole file again.
    /// </summary>
    public bool FlushDns { get => _flushDns; set => SetField(ref _flushDns, value); }

    /// <summary>Write up to 9 remote names per line.</summary>
    public bool CompactMode { get => _compactMode; set => SetField(ref _compactMode, value); }

    /// <summary>Maximal aufbewahrte Backups (0 = unbegrenzt).</summary>
    public int MaxBackups { get => _maxBackups; set => SetField(ref _maxBackups, Math.Clamp(value, 0, 10000)); }

    /// <summary>Set the read-only attribute after writing.</summary>
    public bool SetReadOnly { get => _setReadOnly; set => SetField(ref _setReadOnly, value); }

    public int HttpTimeoutSeconds
    {
        get => _httpTimeoutSeconds;
        set => SetField(ref _httpTimeoutSeconds, Math.Clamp(value, 5, 600));
    }

    // --- Synchronization ---
    /// <summary>Check after boot, sign-in, wake-up and network connection whether a sync is due.</summary>
    public bool SyncOnStartup { get => _syncOnStartup; set => SetField(ref _syncOnStartup, value); }

    public int SyncIntervalHours
    {
        get => _syncIntervalHours;
        set
        {
            if (SetField(ref _syncIntervalHours, Math.Clamp(value, 1, 24 * 30)))
                OnPropertyChanged(nameof(NextSyncText));
        }
    }

    /// <summary>Longest wait for an internet connection in silent mode.</summary>
    public int NetworkWaitSeconds
    {
        get => _networkWaitSeconds;
        set => SetField(ref _networkWaitSeconds, Math.Clamp(value, 0, 1800));
    }

    public DateTime? LastApplied { get => _lastApplied; set => SetField(ref _lastApplied, value); }

    /// <summary>Last attempt, successful or not.</summary>
    public DateTime? LastSyncRun
    {
        get => _lastSyncRun;
        set { if (SetField(ref _lastSyncRun, value)) OnPropertyChanged(nameof(LastSyncText)); }
    }

    /// <summary>Last sync that reached the sources; the next one is due from here.</summary>
    public DateTime? LastSyncSuccess
    {
        get => _lastSyncSuccess;
        set { if (SetField(ref _lastSyncSuccess, value)) OnPropertyChanged(nameof(NextSyncText)); }
    }

    public string? LastSyncResult
    {
        get => _lastSyncResult;
        set { if (SetField(ref _lastSyncResult, value)) OnPropertyChanged(nameof(LastSyncText)); }
    }

    [JsonIgnore]
    public string LastSyncText => LastSyncRun is DateTime d
        ? Loc.T("Sync.Last", d, LastSyncResult)
        : Loc.T("Sync.Never");

    [JsonIgnore]
    public string NextSyncText => LastSyncSuccess is DateTime
        ? Loc.T("Sync.NextDue", SyncSchedule.NextDue(this))
        : Loc.T("Sync.Due");

    // --- Program updates ---
    /// <summary>URL or path of a latest.json, or the GitHub API "…/releases/latest". Empty = no update check.</summary>
    public string UpdateFeedUrl { get => _updateFeedUrl; set => SetField(ref _updateFeedUrl, (value ?? "").Trim()); }

    public bool CheckUpdatesOnStart { get => _checkUpdatesOnStart; set => SetField(ref _checkUpdatesOnStart, value); }

    /// <summary>Install new versions during the background sync.</summary>
    public bool AutoInstallUpdates { get => _autoInstallUpdates; set => SetField(ref _autoInstallUpdates, value); }

    public DateTime? LastUpdateCheck { get => _lastUpdateCheck; set => SetField(ref _lastUpdateCheck, value); }

    // --- Window ---
    public WindowPlacement? Window { get; set; }
}

public sealed class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>Decides when a sync is due.</summary>
public static class SyncSchedule
{
    /// <summary>A trigger shortly before the interval ends already counts (5 %, at most 60 min).</summary>
    public static TimeSpan Tolerance(AppSettings s) =>
        TimeSpan.FromMinutes(Math.Min(60, s.SyncIntervalHours * 60 * 0.05));

    public static DateTime NextDue(AppSettings s) =>
        (s.LastSyncSuccess ?? DateTime.MinValue) + TimeSpan.FromHours(s.SyncIntervalHours) - Tolerance(s);

    public static bool IsDue(AppSettings s, DateTime now) =>
        s.LastSyncSuccess is not DateTime last || now < last || now >= NextDue(s);
}
