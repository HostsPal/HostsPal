using System.Windows;
using System.Windows.Controls;
using HostsPal.Infrastructure;
using HostsPal.Models;
using HostsPal.Services;

namespace HostsPal.Views;

/// <summary>A suggestion with size, load time and "already added".</summary>
public sealed class PresetItem(SourcePreset preset, bool added)
{
    public SourcePreset Preset { get; } = preset;
    public string Name => Preset.Name;
    public string Text => Loc.T(Preset.TextKey);
    public string Size => Loc.T("SourceDialog.PresetSize", Preset.Names, Math.Ceiling(DnsLoadMonitor.Estimate(Preset.Names)));
    public bool IsNew => !added;
    public string Badge => added ? Loc.T("SourceDialog.PresetAdded") : Preset.Recommended ? Loc.T("SourceDialog.PresetRecommended") : "";
    public string AccessibleName => string.Join(", ", new[] { Name, Badge, Size, Text }.Where(t => t.Length > 0));
}

public partial class SourceDialog : Window
{
    public RemoteSource Source { get; }

    public SourceDialog(RemoteSource source, bool isNew, IEnumerable<string>? existingUrls = null)
    {
        InitializeComponent();
        Source = source;
        Title = Loc.T(isNew ? "SourceDialog.TitleAdd" : "SourceDialog.TitleEdit");

        var existing = new HashSet<string>(existingUrls ?? [], StringComparer.OrdinalIgnoreCase);
        PresetBox.ItemsSource = KnownSources.Presets.Select(p => new PresetItem(p, existing.Contains(p.Url))).ToList();
        if (!isNew)
        {
            PresetLabel.Visibility = Visibility.Collapsed;
            PresetBox.Visibility = Visibility.Collapsed;
        }

        NameBox.Text = source.Name;
        UrlBox.Text = source.Url;
        EnabledBox.IsChecked = source.Enabled;
        Loaded += (_, _) => (isNew ? (Control)PresetBox : NameBox).Focus();
    }

    private void PresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PresetBox.SelectedItem is not PresetItem { Preset: var p }) return;
        NameBox.Text = p.Name;
        UrlBox.Text = p.Url;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            ErrorText.Text = Loc.T("SourceDialog.ErrUrl");
            ErrorBox.Visibility = Visibility.Visible;
            return;
        }

        Source.Url = url;
        Source.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? uri.Host : NameBox.Text.Trim();
        Source.Enabled = EnabledBox.IsChecked == true;
        DialogResult = true;
    }
}
