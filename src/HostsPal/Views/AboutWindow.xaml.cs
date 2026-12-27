using System.Reflection;
using System.Windows;
using HostsPal.Infrastructure;

namespace HostsPal.Views;

/// <summary>Version, links, disclaimer and license texts.</summary>
public partial class AboutWindow : Window
{
    private static AboutWindow? _open;

    private AboutWindow()
    {
        InitializeComponent();
        var copyright = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        VersionText.Text = Loc.T("About.Version", AppState.Version) + (string.IsNullOrEmpty(copyright) ? "" : "  ·  " + copyright);
        LicenseBox.Text = ReadResource("HostsPal.LICENSE.txt") + "\n\n" + new string('-', 60) + "\n\n"
                          + ReadResource("HostsPal.THIRD-PARTY-NOTICES.txt");
        Closed += (_, _) => _open = null;
    }

    /// <summary>Shows the window, only once at a time.</summary>
    public static void ShowWindow()
    {
        if (_open != null)
        {
            if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
            _open.Activate();
            return;
        }
        var owner = Application.Current?.MainWindow;
        _open = new AboutWindow();
        if (owner is { IsVisible: true }) _open.Owner = owner;
        else
        {
            _open.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            _open.ShowInTaskbar = true;
        }
        _open.Show();
        _open.Activate();
    }

    private static string ReadResource(string name)
    {
        using var stream = typeof(AboutWindow).Assembly.GetManifestResourceStream(name);
        if (stream == null) return "";
        using var reader = new StreamReader(stream);
        return Reflow(reader.ReadToEnd());
    }

    /// <summary>Joins hard-wrapped lines so the text box can wrap them itself; drops Markdown code fences.</summary>
    private static string Reflow(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').Where(l => !l.TrimStart().StartsWith("```"));
        var paragraphs = string.Join("\n", lines).Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        return string.Join("\n\n", paragraphs.Select(par =>
        {
            var parts = par.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            bool keepLines = parts.Any(l => l.StartsWith('-') || l.StartsWith('#'));
            return string.Join(keepLines ? "\n" : " ", parts);
        }).Where(p => p.Length > 0)).Trim();
    }

    private void Link_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch { /* no browser */ }
        e.Handled = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
