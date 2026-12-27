using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using HostsPal.Infrastructure;

namespace HostsPal.Services;

public sealed record UpdateInfo(Version Version, string DownloadUrl, string? Sha256, string? Notes, string? PageUrl)
{
    public string VersionText => Version.ToString(3);
}

/// <summary>
/// Program updates from a latest.json (URL or path)
///   { "version": "1.1.0", "url": "HostsPal.exe", "sha256": "…", "notes": "…" }
/// or the GitHub API ("…/releases/latest"). Nothing is installed without a matching SHA-256.
/// </summary>
public static class UpdateService
{
    public static Version CurrentVersion { get; } =
        typeof(UpdateService).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 0, 0);

    private static string UpdateDir => Path.Combine(AppPaths.DataDir, "updates");

    private static HttpClient CreateClient() => new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15)
    })
    {
        Timeout = TimeSpan.FromMinutes(5),
        DefaultRequestHeaders = { { "User-Agent", $"HostsPal/{AppState.Version}" } }
    };

    /// <summary>The newer version, or null if HostsPal is up to date.</summary>
    public static async Task<UpdateInfo?> CheckAsync(string feed, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(feed))
            throw new InvalidOperationException(Loc.T("Updates.NoFeed"));

        var (json, baseUri) = await ReadTextAsync(feed.Trim(), ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        UpdateInfo info = root.TryGetProperty("tag_name", out _)
            ? ParseGitHubRelease(root)
            : ParseManifest(root, baseUri);

        Logger.Info($"Update check: installed {CurrentVersion.ToString(3)}, available {info.VersionText}");
        return info.Version > CurrentVersion ? info : null;
    }

    private static UpdateInfo ParseManifest(JsonElement root, Uri baseUri)
    {
        var version = ParseVersion(Str(root, "version") ?? throw new InvalidDataException("latest.json: \"version\" missing."));
        var url = Str(root, "url") ?? throw new InvalidDataException("latest.json: \"url\" missing.");
        var absolute = new Uri(baseUri, url).ToString();
        return new UpdateInfo(version, absolute, Str(root, "sha256"), Str(root, "notes"), Str(root, "page"));
    }

    private static UpdateInfo ParseGitHubRelease(JsonElement root)
    {
        var version = ParseVersion(Str(root, "tag_name")!);
        var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        JsonElement? best = null;
        if (root.TryGetProperty("assets", out var assets))
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = Str(a, "name") ?? "";
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (best == null || name.Contains(arch, StringComparison.OrdinalIgnoreCase)) best = a;
            }
        }
        if (best is not JsonElement asset)
            throw new InvalidDataException(Loc.T("Update.ErrNoExe"));

        var digest = Str(asset, "digest"); // "sha256:…"
        var sha = digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null;
        return new UpdateInfo(version, Str(asset, "browser_download_url")!, sha, Str(root, "body"), Str(root, "html_url"));
    }

    /// <summary>Downloads and verifies the new version; returns the file path.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.Sha256))
            throw new InvalidDataException(Loc.T("Update.ErrNoChecksum"));

        Directory.CreateDirectory(UpdateDir);
        var target = Path.Combine(UpdateDir, $"HostsPal-{info.VersionText}.exe");
        var tmp = target + ".download";

        if (IsLocal(info.DownloadUrl, out var localPath))
        {
            File.Copy(localPath, tmp, overwrite: true);
        }
        else
        {
            using var http = CreateClient();
            using var resp = await http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            await using var fs = File.Create(tmp);
            await resp.Content.CopyToAsync(fs, ct);
        }

        var actual = await Task.Run(() => Hash(tmp), ct);
        if (!actual.Equals(info.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(tmp);
            throw new InvalidDataException(Loc.T("Update.ErrChecksum", info.Sha256, actual));
        }
        if (!IsWindowsExe(tmp))
        {
            File.Delete(tmp);
            throw new InvalidDataException(Loc.T("Update.ErrNotExe"));
        }

        File.Move(tmp, target, overwrite: true);
        Logger.Info($"Update {info.VersionText} downloaded and verified (SHA-256 {actual})");
        return target;
    }

    /// <summary>Replaces the running EXE: Windows allows renaming it, the next start removes the old file.</summary>
    public static void Apply(string newExe, Version newVersion)
    {
        var target = AppPaths.ExePath;
        if (!AppPaths.IsSingleFile)
            throw new InvalidOperationException(Loc.T("Update.ErrNotSingleFile"));

        var old = target + ".old";
        try { if (File.Exists(old)) File.Delete(old); }
        catch { old = target + $".{DateTime.Now:yyyyMMddHHmmss}.old"; }

        File.Move(target, old);
        try
        {
            File.Copy(newExe, target);
        }
        catch
        {
            File.Move(old, target); // roll back
            throw;
        }

        if (InstallService.IsRunningInstalledCopy)
            InstallService.UpdateRegistration(newVersion.ToString(3));
        try { File.Delete(newExe); } catch { /* ignorieren */ }
        Logger.Info($"Update to {newVersion.ToString(3)} installed ({target})");
    }

    /// <summary>Removes leftovers of earlier updates.</summary>
    public static void CleanupOldVersions()
    {
        try
        {
            foreach (var f in Directory.GetFiles(AppPaths.ExeDir, Path.GetFileName(AppPaths.ExePath) + "*.old"))
            {
                try { File.Delete(f); } catch { /* noch in Verwendung */ }
            }
        }
        catch { /* ignorieren */ }
    }

    // --- Helpers ---
    private static async Task<(string Text, Uri Base)> ReadTextAsync(string feed, CancellationToken ct)
    {
        if (IsLocal(feed, out var path))
            return (await File.ReadAllTextAsync(path, ct), new Uri(Path.GetFullPath(path)));

        using var http = CreateClient();
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        var text = await http.GetStringAsync(feed, ct);
        return (text, new Uri(feed));
    }

    private static bool IsLocal(string location, out string path)
    {
        if (Uri.TryCreate(location, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            path = "";
            return false;
        }
        path = uri is { IsFile: true } ? uri.LocalPath : location;
        return true;
    }

    private static Version ParseVersion(string text)
    {
        var t = text.Trim().TrimStart('v', 'V');
        int dash = t.IndexOfAny(new[] { '-', '+' });
        if (dash > 0) t = t[..dash];
        return Version.TryParse(t, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build))
            : throw new InvalidDataException(Loc.T("Update.ErrVersion", text));
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    public static string Hash(string file)
    {
        using var fs = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    private static bool IsWindowsExe(string file)
    {
        var buf = new byte[2];
        using var fs = File.OpenRead(file);
        return fs.Length > 1024 * 1024 && fs.Read(buf, 0, 2) == 2 && buf[0] == 'M' && buf[1] == 'Z';
    }
}
