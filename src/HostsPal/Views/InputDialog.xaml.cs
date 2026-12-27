using System.Windows;
using System.Windows.Controls;
using HostsPal.Infrastructure;

namespace HostsPal.Views;

public partial class InputDialog : Window
{
    private InputDialog(string title, string prompt, string value, IEnumerable<string>? suggestions)
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        InputBox.ItemsSource = suggestions?.ToList() ?? new List<string>();
        InputBox.Text = value;
        Loaded += (_, _) =>
        {
            InputBox.Focus();
            if (InputBox.Template.FindName("PART_EditableTextBox", InputBox) is TextBox tb) tb.SelectAll();
        };
    }

    /// <summary>Zeigt den Dialog. Liefert null bei Abbruch.</summary>
    public static string? Ask(string title, string prompt, string value, IEnumerable<string>? suggestions = null)
    {
        var dlg = new InputDialog(title, prompt, value, suggestions) { Owner = Dialogs.Owner };
        return dlg.ShowDialog() == true ? dlg.InputBox.Text : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
