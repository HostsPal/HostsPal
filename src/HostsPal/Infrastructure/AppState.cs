using System.Reflection;

namespace HostsPal.Infrastructure;

public static class AppState
{
    public static CommandLineOptions Options { get; set; } = new();

    /// <summary>The user declined the UAC prompt at start.</summary>
    public static bool ElevationDeclined { get; set; }

    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
}

public sealed class CommandLineOptions
{
    public bool SilentUpdate { get; private set; }
    public bool Force { get; private set; }
    public bool Install { get; private set; }
    public bool Uninstall { get; private set; }
    /// <summary>--quiet: (un)install without dialogs, e.g. for winget.</summary>
    public bool Quiet { get; private set; }
    public bool NoElevate { get; private set; }
    /// <summary>--tray: start hidden in the notification area.</summary>
    public bool Tray { get; private set; }
    public string? HostsFile { get; private set; }

    public static CommandLineOptions Parse(string[] args)
    {
        var o = new CommandLineOptions();
        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i].Trim().ToLowerInvariant();
            switch (a)
            {
                case "--silent-update":
                case "/silent-update":
                    o.SilentUpdate = true;
                    break;
                case "--force":
                    o.Force = true;
                    break;
                case "--install":
                    o.Install = true;
                    break;
                case "--uninstall":
                    o.Uninstall = true;
                    break;
                case "--quiet":
                    o.Quiet = true;
                    break;
                case "--no-elevate":
                    o.NoElevate = true;
                    break;
                case "--tray":
                    o.Tray = true;
                    break;
                case "--hosts-file":
                    if (i + 1 < args.Length) o.HostsFile = args[++i];
                    break;
            }
        }
        return o;
    }
}
