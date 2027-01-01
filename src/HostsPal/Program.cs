using System.Text;
using System.Windows;
using HostsPal.Infrastructure;
using HostsPal.Services;

namespace HostsPal;

/// <summary>Entry point: chooses between UI, silent mode and (un)installation before WPF starts.</summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        var options = CommandLineOptions.Parse(args);
        AppState.Options = options;

        if (!string.IsNullOrWhiteSpace(options.HostsFile))
            AppPaths.HostsPath = Path.GetFullPath(options.HostsFile);

        // UI language (also used for texts written by the background sync)
        Loc.Init(ConfigService.PeekSetting("language"));

        if (options.SilentUpdate)
            return SilentUpdater.Run(options.Force);

        // Already running? Bring it to the front, without a second UAC prompt.
        bool gui = !options.Install && !options.Uninstall;
        if (!gui && options.Quiet)
            return RunQuiet(options, args);

        if (gui && SingleInstance.IsRunning())
        {
            SingleInstance.Broadcast(SingleInstance.ShowMessage);
            return 0;
        }

        // Dialogs before and during (un)installation: closing one must not end the program
        if (!gui) App.Create().ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // Request administrator rights (also for --install/--uninstall)
        if (!Admin.IsAdministrator() && !options.NoElevate && !AppPaths.IsCustomHostsPath)
        {
            if (Admin.TryRestartElevated(args))
                return 0;                      // the elevated instance is running, this one exits
            if (options.Install || options.Uninstall)
            {
                Dialogs.Warn(Loc.T("Program.NeedAdmin"));
                return 2;
            }
            AppState.ElevationDeclined = true; // user declined → read-only mode
        }

        if (options.Uninstall)
            return InstallService.UninstallInteractive() ? 0 : 1;

        if (options.Install)
        {
            try
            {
                var cfg = ConfigService.Load(out _);
                InstallService.Install(cfg.Settings);
                Dialogs.Info(Loc.T("Program.Installed", InstallService.InstallDir));
                return 0;
            }
            catch (Exception ex)
            {
                Dialogs.Error(Loc.T("Program.InstallFailed", ex.Message));
                return 1;
            }
        }

        if (!SingleInstance.TryAcquire())
        {
            SingleInstance.Broadcast(SingleInstance.ShowMessage);
            return 0;
        }

        return App.Create().Run();
    }

    /// <summary>
    /// --install/--uninstall with --quiet: no dialogs except the UAC prompt.
    /// Exit codes: 0 = OK, 1 = error (see the log), 2 = no administrator rights.
    /// </summary>
    private static int RunQuiet(CommandLineOptions options, string[] args)
    {
        if (!Admin.IsAdministrator())
            return options.NoElevate ? 2 : Admin.RunElevated(args, wait: true) ?? 2;
        try
        {
            if (options.Uninstall) InstallService.UninstallQuiet();
            else InstallService.InstallQuiet();
            return 0;
        }
        catch (Exception ex)
        {
            Logger.Error((options.Uninstall ? "Uninstall: " : "Installation: ") + ex);
            return 1;
        }
    }
}
