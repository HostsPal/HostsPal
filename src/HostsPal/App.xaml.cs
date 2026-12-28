using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using HostsPal.Infrastructure;
using HostsPal.Services;
using HostsPal.Views;

namespace HostsPal;

public partial class App : Application
{
    /// <summary>Loads styles and colors; also used for the dialogs of --install and --uninstall.</summary>
    public static App Create()
    {
        var app = new App();
        app.InitializeComponent();
        Theme.Apply(ConfigService.PeekSetting("theme"));
        return app;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // The first dialog of --install and --uninstall gets here too: no main window then
        if (AppState.Options.Install || AppState.Options.Uninstall) return;

        // Numbers and dates in bindings follow the system culture
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));

        DispatcherUnhandledException += OnUnhandledException;

        var window = new MainWindow();
        MainWindow = window;
        // --tray: start with the tray icon only
        if (!AppState.Options.Tray)
            window.Show();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Logger.Error("Unhandled exception: " + e.Exception);
        Dialogs.Error(Loc.T("App.UnexpectedError", e.Exception.Message));
        e.Handled = true;
    }
}
