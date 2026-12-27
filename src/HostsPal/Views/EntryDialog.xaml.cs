using System.Windows;
using HostsPal.Infrastructure;
using HostsPal.Models;
using HostsPal.Services;

namespace HostsPal.Views;

public partial class EntryDialog : Window
{
    private static readonly char[] Separators = { ' ', '\t', '\r', '\n', ',', ';' };
    private readonly bool _isNew;

    public List<HostEntry> Result { get; } = new();

    public EntryDialog(HostEntry template, IEnumerable<string> groups, bool isNew)
    {
        InitializeComponent();
        _isNew = isNew;
        Title = Loc.T(isNew ? "EntryDialog.TitleAdd" : "EntryDialog.TitleEdit");

        IpBox.ItemsSource = new[] { "127.0.0.1", "0.0.0.0", "::1" };
        IpBox.Text = template.Ip;
        HostBox.Text = template.Host;
        CommentBox.Text = template.Comment;
        GroupBox.ItemsSource = groups.ToList();
        GroupBox.Text = template.Group;
        EnabledBox.IsChecked = template.Enabled;

        if (isNew)
        {
            HostLabel.Text = Loc.T("EntryDialog.HostMulti");
            HostBox.AcceptsReturn = true;
            HostBox.Height = 90;
            HostBox.VerticalContentAlignment = VerticalAlignment.Top;
        }

        Loaded += (_, _) =>
        {
            HostBox.Focus();
            HostBox.SelectAll();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var ip = (IpBox.Text ?? "").Trim();
        if (!HostsParser.IsValidIp(ip))
        {
            ShowError(Loc.T("EntryDialog.ErrIp"));
            return;
        }

        var hosts = (HostBox.Text ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(h => h.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (hosts.Count == 0)
        {
            ShowError(Loc.T("EntryDialog.ErrNoHost"));
            return;
        }

        var invalid = hosts.Where(h => !HostsParser.IsValidHostname(h)).ToList();
        if (invalid.Count > 0)
        {
            ShowError(Loc.T("EntryDialog.ErrInvalidHost", string.Join(", ", invalid.Take(5))));
            return;
        }

        if (!_isNew && hosts.Count > 1)
        {
            ShowError(Loc.T("EntryDialog.ErrSingleHost"));
            return;
        }

        foreach (var host in hosts)
        {
            Result.Add(new HostEntry
            {
                Ip = ip,
                Host = host,
                Comment = CommentBox.Text,
                Group = GroupBox.Text,
                Enabled = EnabledBox.IsChecked == true
            });
        }
        DialogResult = true;
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorBox.Visibility = Visibility.Visible;
    }
}
