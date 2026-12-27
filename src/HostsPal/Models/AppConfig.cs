using HostsPal.Infrastructure;

namespace HostsPal.Models;

/// <summary>Complete configuration, stored as config.json.</summary>
public sealed class AppConfig
{
    public const int CurrentVersion = 5;

    public int Version { get; set; } = CurrentVersion;
    public List<HostEntry> Entries { get; set; } = new();
    public List<string> Groups { get; set; } = new();
    public List<RemoteSource> Sources { get; set; } = new();
    public List<string> Whitelist { get; set; } = new();
    public AppSettings Settings { get; set; } = new();

    /// <summary>Defaults for a first start, in the current UI language.</summary>
    public static AppConfig CreateDefault()
    {
        var cfg = new AppConfig
        {
            Groups = { Loc.T("Default.GroupDev"), Loc.T("Default.GroupTemp") },
            Whitelist =
            {
                "# " + Loc.T("Default.Whitelist1"),
                "# " + Loc.T("Default.Whitelist2"),
            }
        };
        foreach (var preset in KnownSources.Presets.Where(p => p.DefaultIncluded))
        {
            cfg.Sources.Add(new RemoteSource
            {
                Name = preset.Name,
                Url = preset.Url,
                Enabled = preset.Recommended
            });
        }
        return cfg;
    }

    /// <summary>Updates older configurations; returns a description of the changes for the log, or null.</summary>
    public string? Migrate()
    {
        if (Version >= CurrentVersion) return null;
        var changes = new List<string>();

        if (Version < 3 && Settings.FlushDns)
        {
            Settings.FlushDns = false;
            changes.Add("turned off the extra DNS flush after writing");
        }

        if (Version < 4)
        {
            int removed = Sources.RemoveAll(s => !s.Enabled && s.EntryCount == 0 && KnownSources.FormerPresets.Contains(s.Url));
            if (removed > 0) changes.Add($"removed {removed} unused former preset(s) (OISD wildcard lists)");
        }

        if (Version < 5 && AppSettings.OldUpdateFeeds.Contains(Settings.UpdateFeedUrl, StringComparer.OrdinalIgnoreCase))
        {
            Settings.UpdateFeedUrl = AppSettings.DefaultUpdateFeed;
            changes.Add("update feed moved to " + AppSettings.DefaultUpdateFeed);
        }

        foreach (var url in KnownSources.Retired)
        {
            int removed = Sources.RemoveAll(s => string.Equals(s.Url, url, StringComparison.OrdinalIgnoreCase));
            if (removed > 0) changes.Add($"removed discontinued source {url}");
        }
        foreach (var src in Sources)
        {
            if (KnownSources.Moved.TryGetValue(src.Url, out var newUrl))
            {
                changes.Add($"moved source {src.Url} → {newUrl}");
                src.Url = newUrl;
                src.ETag = null;
                src.LastModified = null;
            }
        }

        Version = CurrentVersion;
        return changes.Count > 0 ? string.Join("; ", changes) : "no changes";
    }
}

/// <summary>A suggested blocklist. <paramref name="Names"/>: size when last checked.</summary>
public sealed record SourcePreset(string Name, string Url, int Names, string TextKey,
    bool Recommended = false, bool DefaultIncluded = false);

/// <summary>
/// Suggested blocklists in hosts format, from small to large. Wildcard-only lists such as OISD
/// are left out: a hosts file cannot block subdomains.
/// </summary>
public static class KnownSources
{
    public static IReadOnlyList<SourcePreset> Presets { get; } = new[]
    {
        new SourcePreset("AdAway", "https://adaway.org/hosts.txt",
            6_500, "Preset.AdAway", Recommended: true, DefaultIncluded: true),
        new SourcePreset("Peter Lowe", "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=hosts&showintro=0&mimetype=plaintext",
            3_600, "Preset.PeterLowe", Recommended: true, DefaultIncluded: true),
        new SourcePreset("StevenBlack Unified", "https://raw.githubusercontent.com/StevenBlack/hosts/master/hosts",
            86_000, "Preset.StevenBlack", DefaultIncluded: true),
        new SourcePreset("StevenBlack + fakenews + gambling", "https://raw.githubusercontent.com/StevenBlack/hosts/master/alternates/fakenews-gambling/hosts",
            95_000, "Preset.StevenBlackPlus"),
        new SourcePreset("HaGeZi Light", "https://raw.githubusercontent.com/hagezi/dns-blocklists-legacy/main/hosts/light.txt",
            172_000, "Preset.HageziLight"),
        new SourcePreset("HaGeZi Multi Normal", "https://raw.githubusercontent.com/hagezi/dns-blocklists-legacy/main/hosts/multi.txt",
            386_000, "Preset.HageziNormal"),
    };

    /// <summary>Discontinued lists, removed from existing configurations.</summary>
    public static IReadOnlyList<string> Retired { get; } = new[]
    {
        "https://urlhaus.abuse.ch/downloads/hostfile/",   // HTTP 410 Gone since 2026
    };

    /// <summary>Former presets that are no longer suggested.</summary>
    public static IReadOnlySet<string> FormerPresets { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "https://small.oisd.nl/domainswild",
        "https://big.oisd.nl/domainswild",
    };

    /// <summary>Lists that moved to a new address.</summary>
    public static IReadOnlyDictionary<string, string> Moved { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["https://raw.githubusercontent.com/hagezi/dns-blocklists/main/hosts/pro.txt"] =
                "https://raw.githubusercontent.com/hagezi/dns-blocklists-legacy/main/hosts/pro.txt",
        };
}
