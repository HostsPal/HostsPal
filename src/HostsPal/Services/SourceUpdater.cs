using System.Net;
using HostsPal.Infrastructure;
using HostsPal.Models;

namespace HostsPal.Services;

/// <summary>Downloads blocklists (ETag/If-Modified-Since) into the cache.</summary>
public sealed class SourceUpdater : IDisposable
{
    private readonly HttpClient _http;

    public SourceUpdater(int timeoutSeconds)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            // Fail fast right after boot; the retries take care of the rest
            ConnectTimeout = TimeSpan.FromSeconds(15),
            AllowAutoRedirect = true
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, 600)) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"HostsPal/{AppState.Version} (Windows hosts manager)");
    }

    /// <summary>Like <see cref="UpdateAsync"/>, with retries on temporary errors.</summary>
    public async Task<bool> UpdateWithRetryAsync(RemoteSource src, IReadOnlyList<TimeSpan> delays,
        Action<string>? log = null, CancellationToken ct = default)
    {
        for (int attempt = 0; ; attempt++)
        {
            if (await UpdateAsync(src, ct)) return true;
            if (attempt >= delays.Count || !IsTransient(src)) return false;
            log?.Invoke($"  Attempt {attempt + 1} for \"{src.Name}\" failed ({src.LastError ?? "HTTP " + src.HttpStatus}) – " +
                        $"retrying in {delays[attempt].TotalSeconds:0} s");
            await Task.Delay(delays[attempt], ct);
        }
    }

    /// <summary>True if another attempt makes sense.</summary>
    public static bool IsTransient(RemoteSource src) =>
        (src.HttpStatus is null or 408 or 429 or >= 500) && src.LastError != InvalidUrlError;

    private static string InvalidUrlError => Loc.T("Source.InvalidUrl");

    /// <summary>Updates one source; true on success, including 304.</summary>
    public async Task<bool> UpdateAsync(RemoteSource src, CancellationToken ct = default)
    {
        src.IsUpdating = true;
        try
        {
            bool cached = SourceCache.Exists(src.Id);
            var result = await DownloadAsync(src, conditional: cached, ct);
            if (result == HttpStatusCode.NotModified && !cached)
                result = await DownloadAsync(src, conditional: false, ct);
            return (result is HttpStatusCode.OK or HttpStatusCode.NotModified) && !src.HasError;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            src.HttpStatus = null;
            src.LastError = Loc.T("Source.Timeout");
            return false;
        }
        catch (Exception ex)
        {
            src.HttpStatus = null;
            src.LastError = ex.InnerException?.Message ?? ex.Message;
            return false;
        }
        finally
        {
            src.LastChecked = DateTime.Now;
            src.IsUpdating = false;
        }
    }

    private async Task<HttpStatusCode> DownloadAsync(RemoteSource src, bool conditional, CancellationToken ct)
    {
        if (!Uri.TryCreate(src.Url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            src.HttpStatus = null;
            src.LastError = InvalidUrlError;
            return 0;
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        if (conditional)
        {
            if (!string.IsNullOrEmpty(src.ETag)) req.Headers.TryAddWithoutValidation("If-None-Match", src.ETag);
            if (!string.IsNullOrEmpty(src.LastModified)) req.Headers.TryAddWithoutValidation("If-Modified-Since", src.LastModified);
        }

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        src.HttpStatus = (int)resp.StatusCode;

        if (resp.StatusCode == HttpStatusCode.NotModified)
        {
            src.LastError = null;
            if (src.EntryCount == 0) src.EntryCount = await Task.Run(() => SourceCache.Count(src.Id), ct);
            return resp.StatusCode;
        }

        if (!resp.IsSuccessStatusCode)
        {
            src.LastError = resp.ReasonPhrase ?? "Error";
            return resp.StatusCode;
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        var (hosts, wildcards) = await Task.Run(() =>
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            using var reader = new StreamReader(stream);
            int w = HostsParser.ParseBlocklist(reader, set);
            return (set, w);
        }, ct);

        if (hosts.Count == 0)
        {
            src.LastError = Loc.T("Source.NoEntries");
            return HttpStatusCode.OK;
        }

        await Task.Run(() => SourceCache.Write(src.Id, hosts), ct);

        src.EntryCount = hosts.Count;
        // Made for DNS filters: a hosts file does not cover the subdomains
        src.IsWildcardList = wildcards > hosts.Count / 2;
        src.LastUpdate = DateTime.Now;
        src.ETag = resp.Headers.ETag?.ToString();
        src.LastModified = resp.Content.Headers.LastModified?.ToString("R");
        src.LastError = null;
        return HttpStatusCode.OK;
    }

    public void Dispose() => _http.Dispose();
}
