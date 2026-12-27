using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using HostsPal.Infrastructure;
using HostsPal.Views;

namespace HostsPal;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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
