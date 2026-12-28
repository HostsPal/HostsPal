using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using HostsPal.Infrastructure;
using HostsPal.Models;

namespace HostsPal.Services;

public static class ConfigService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly object Sync = new();

    /// <summary>Hint for the UI if a broken config.json was set aside.</summary>
    public static string? LoadWarning { get; private set; }

    public static AppConfig Load(out bool isNew)
    {
        isNew = false;
        LoadWarning = null;
        var file = AppPaths.ConfigFile;

        if (!File.Exists(file))
        {
            isNew = true;
            return AppConfig.CreateDefault();
        }

        try
        {
            var json = File.ReadAllText(file, Encoding.UTF8);
            var cfg = JsonSerializer.Deserialize<AppConfig>(json, Options) ?? AppConfig.CreateDefault();
            cfg.Entries ??= new();
            cfg.Groups ??= new();
            cfg.Sources ??= new();
            cfg.Whitelist ??= new();
            cfg.Settings ??= new();

            if (cfg.Migrate() is { } changes)
            {
                Logger.Info($"config.json migrated to version {AppConfig.CurrentVersion}: {changes}");
                try { Save(cfg); } catch { /* read-only access – migrated again next time */ }
            }
            return cfg;
        }
        catch (JsonException ex)
        {
            var broken = file + $".broken-{DateTime.Now:yyyyMMdd-HHmmss}";
            try { File.Move(file, broken); } catch { /* ignore */ }
            LoadWarning = Loc.T("Config.Broken", broken, ex.Message);
            Logger.Error("config.json is corrupt: " + ex.Message);
            isNew = true;
            return AppConfig.CreateDefault();
        }
    }

    /// <summary>Reads only the language, before the UI exists.</summary>
    public static string? PeekSetting(string name)
    {
        try
        {
            if (!File.Exists(AppPaths.ConfigFile)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(AppPaths.ConfigFile, Encoding.UTF8),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return doc.RootElement.TryGetProperty("settings", out var s) &&
                   s.TryGetProperty(name, out var l) && l.ValueKind == JsonValueKind.String
                ? l.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    public static void Save(AppConfig cfg)
    {
        lock (Sync)
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            var json = JsonSerializer.Serialize(cfg, Options);
            var file = AppPaths.ConfigFile;
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, file, overwrite: true);
        }
    }

    /// <summary>Changes the config.json on disk, so a long background run does not overwrite changes made in the UI.</summary>
    public static void Update(Action<AppConfig> change)
    {
        lock (Sync)
        {
            var fresh = Load(out _);
            change(fresh);
            Save(fresh);
        }
    }

    /// <summary>Exports the configuration.</summary>
    public static void ExportTo(AppConfig cfg, string path) =>
        File.WriteAllText(path, JsonSerializer.Serialize(cfg, Options), new UTF8Encoding(false));

    /// <summary>Reads an exported configuration; throws if it is invalid.</summary>
    public static AppConfig ImportFrom(string path)
    {
        var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path, Encoding.UTF8), Options)
                  ?? throw new InvalidDataException(Loc.T("Config.NotHostsPal"));
        cfg.Entries ??= new();
        cfg.Groups ??= new();
        cfg.Sources ??= new();
        cfg.Whitelist ??= new();
        cfg.Settings ??= new();
        return cfg;
    }

    public static DateTime LastWriteTime =>
        File.Exists(AppPaths.ConfigFile) ? File.GetLastWriteTimeUtc(AppPaths.ConfigFile) : DateTime.MinValue;

    /// <summary>Copies the last load-time measurement.</summary>
    public static void CopyDnsLoad(AppSettings from, AppSettings to)
    {
        if (from.LastDnsLoadTime == null) return;
        to.LastDnsLoadTimedOut = from.LastDnsLoadTimedOut;
        to.LastDnsLoadSeconds = from.LastDnsLoadSeconds;
        to.LastDnsLoadNames = from.LastDnsLoadNames;
        to.LastDnsLoadTime = from.LastDnsLoadTime;
    }

    /// <summary>Copies only the download status of the sources from <paramref name="from"/>.</summary>
    public static void CopySourceStatus(RemoteSource from, RemoteSource to)
    {
        to.EntryCount = from.EntryCount;
        to.LastUpdate = from.LastUpdate;
        to.LastChecked = from.LastChecked;
        to.HttpStatus = from.HttpStatus;
        to.LastError = from.LastError;
        to.ETag = from.ETag;
        to.LastModified = from.LastModified;
        to.IsWildcardList = from.IsWildcardList;
    }
}
