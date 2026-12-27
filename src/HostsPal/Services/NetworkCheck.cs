using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using HostsPal.Infrastructure;

namespace HostsPal.Services;

/// <summary>Checks whether the source servers resolve, e.g. after boot or while Windows loads a large hosts file.</summary>
public static class NetworkCheck
{
    /// <summary>Waits until a source server resolves to a real address; false when the time is over.</summary>
    public static async Task<bool> WaitForInternetAsync(IEnumerable<string> urls, int maxSeconds,
        Action<string>? log = null, CancellationToken ct = default)
    {
        var hosts = urls
            .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri.Host : null)
            .Where(h => !string.IsNullOrEmpty(h))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (hosts.Count == 0) return true;

        var sw = Stopwatch.StartNew();
        bool waiting = false;
        while (true)
        {
            if (NetworkInterface.GetIsNetworkAvailable())
            {
                foreach (var host in hosts)
                {
                    if (await ResolvesAsync(host!, ct))
                    {
                        if (waiting) log?.Invoke($"Network available after {sw.Elapsed.TotalSeconds:0} s.");
                        return true;
                    }
                }
            }

            if (sw.Elapsed.TotalSeconds >= maxSeconds)
            {
                log?.Invoke($"No internet connection after waiting {maxSeconds} s.");
                return false;
            }
            if (!waiting)
            {
                log?.Invoke($"Waiting for an internet connection (max. {maxSeconds} s) …");
                waiting = true;
            }
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }
    }

    private static async Task<bool> ResolvesAsync(string host, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            var addresses = await Dns.GetHostAddressesAsync(host, cts.Token);
            // blocked addresses come from the hosts file itself
            return addresses.Any(a => !IPAddress.IsLoopback(a) &&
                                      !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.IPv6Any) &&
                                      a.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6);
        }
        catch
        {
            return false;
        }
    }
}
