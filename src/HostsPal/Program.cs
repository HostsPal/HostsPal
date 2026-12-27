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
        Loc.Init(ConfigService.PeekLanguage());

        if (options.SilentUpdate)
            return SilentUpdater.Run(options.Force);

        // Already running? Bring it to the front, without a second UAC prompt.
        bool gui = !options.Install && !options.Uninstall;
        if (gui && SingleInstance.IsRunning())
        {
            SingleInstance.Broadcast(SingleInstance.ShowMessage);
            return 0;
        }

        // Request administrator rights (also for --install/--uninstall)
        if (!Admin.IsAdministrator() && !options.NoElevate && !AppPaths.IsCustomHostsPath)
        {
            if (Admin.TryRestartElevated(args))
                return 0;                      // the elevated instance is running, this one exits
            if (options.Install || options.Uninstall)
            {
                MessageBox.Show(Loc.T("Program.NeedAdmin"), "HostsPal", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                MessageBox.Show(Loc.T("Program.Installed", InstallService.InstallDir), "HostsPal",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(Loc.T("Program.InstallFailed", ex.Message), "HostsPal", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        if (!SingleInstance.TryAcquire())
        {
            SingleInstance.Broadcast(SingleInstance.ShowMessage);
            return 0;
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
