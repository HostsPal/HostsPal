using System.Windows;
using HostsPal.Views;

namespace HostsPal.Infrastructure;

/// <summary>Message boxes with the right owner window.</summary>
public static class Dialogs
{
    private const string Title = "HostsPal";

    public static Window? Owner =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
        ?? Application.Current?.MainWindow;

    public static MessageBoxResult Show(string text, MessageBoxButton buttons, MessageBoxImage image,
        MessageBoxResult def = MessageBoxResult.None)
    {
        if (Application.Current is { } app)
        {
            if (!app.Dispatcher.CheckAccess())
                return app.Dispatcher.Invoke(() => Show(text, buttons, image, def));
            try { return MessageWindow.Show(Owner, text, buttons, image, def); }
            catch (Exception ex) { Logger.Error("Message window: " + ex); }
        }
        return MessageBox.Show(text, Title, buttons, image, def);
    }

    public static void Info(string text) => Show(text, MessageBoxButton.OK, MessageBoxImage.Information);
    public static void Warn(string text) => Show(text, MessageBoxButton.OK, MessageBoxImage.Warning);
    public static void Error(string text) => Show(text, MessageBoxButton.OK, MessageBoxImage.Error);

    public static bool Confirm(string text, bool warning = false) =>
        Show(text, MessageBoxButton.YesNo, warning ? MessageBoxImage.Warning : MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    public static MessageBoxResult YesNoCancel(string text) =>
        Show(text, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
}
