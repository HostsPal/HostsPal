using System.Diagnostics;
using System.Runtime.InteropServices;
using HostsPal.Infrastructure;

namespace HostsPal.Services;

public static partial class DnsCache
{
    [LibraryImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DnsFlushResolverCacheNative();

    /// <summary>Flushes the Windows DNS cache (API, fallback: ipconfig /flushdns).</summary>
    public static bool Flush()
    {
        try
        {
            if (DnsFlushResolverCacheNative()) return true;
        }
        catch (Exception ex)
        {
            Logger.Warn("DnsFlushResolverCache failed: " + ex.Message);
        }

        try
        {
            var psi = new ProcessStartInfo("ipconfig", "/flushdns")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(15000);
            return p.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Logger.Warn("ipconfig /flushdns failed: " + ex.Message);
            return false;
        }
    }
}
