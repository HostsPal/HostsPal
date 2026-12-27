using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace HostsPal.Services;

/// <summary>
/// Measures how long the Windows DNS client needs to load a new hosts file; until then it answers no
/// lookups at all. The file ends with a unique probe name: once Windows answers it, everything is loaded.
/// </summary>
public static class DnsLoadMonitor
{
    /// <summary>Measured with spread addresses: ~0.45 s per 1,000 names.</summary>
    public const double SecondsPerThousandNames = 0.45;

    /// <summary>Above this load time HostsPal warns in the UI.</summary>
    public const int WarnSeconds = 15;

    public const int MaxSeconds = 300;

    public static double Estimate(int names) => names * SecondsPerThousandNames / 1000.0;

    /// <summary>Load time in seconds, or null after <paramref name="maxSeconds"/>.</summary>
    /// <param name="tick">Called about once per second with the elapsed seconds.</param>
    public static async Task<double?> MeasureAsync(string probeHost, int maxSeconds = MaxSeconds,
        Action<int>? tick = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        Task<IPAddress[]>? lookup = null;
        int lastTick = -1;

        while (sw.Elapsed.TotalSeconds < maxSeconds)
        {
            ct.ThrowIfCancellationRequested();
            int s = (int)sw.Elapsed.TotalSeconds;
            if (s != lastTick) { lastTick = s; tick?.Invoke(s); }

            lookup ??= Dns.GetHostAddressesAsync(probeHost, ct);
            if (!lookup.IsCompleted)
            {
                await Task.Delay(100, ct);
                continue;
            }

            if (IsAnsweredFromHostsFile(lookup))
                return Math.Round(sw.Elapsed.TotalSeconds, 1);

            // "host not found" → the new file is not loaded yet; ask again
            lookup = null;
            await Task.Delay(150, ct);
        }
        return null;
    }

    /// <summary>Windows reports blocked addresses as "no data" (WSANO_DATA) or returns the 0.x address.</summary>
    private static bool IsAnsweredFromHostsFile(Task<IPAddress[]> lookup)
    {
        if (lookup.IsCompletedSuccessfully)
            return lookup.Result.Any(a => a.AddressFamily == AddressFamily.InterNetwork && a.GetAddressBytes()[0] == 0);

        var ex = lookup.Exception?.InnerException;
        while (ex != null && ex is not SocketException) ex = ex.InnerException;
        return ex is SocketException { SocketErrorCode: SocketError.NoData };
    }
}
