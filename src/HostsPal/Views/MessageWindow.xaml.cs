using System.Media;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using HostsPal.Infrastructure;

namespace HostsPal.Views;

/// <summary>Message box in the colors and the language of the program.</summary>
public partial class MessageWindow : Window
{
    private MessageBoxResult _result;

    private MessageWindow(string text, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult def)
    {
        InitializeComponent();
        MessageText.Text = text;
        AutomationProperties.SetHelpText(this, text);

        var (glyph, brush, sound) = image switch
        {
            MessageBoxImage.Error => ("\uEA39", "DangerBrush", SystemSounds.Hand),
            MessageBoxImage.Warning => ("\uE7BA", "WarningDotBrush", SystemSounds.Exclamation),
            MessageBoxImage.Question => ("\uE9CE", "AccentBrush", SystemSounds.Question),
            _ => ("\uE946", "AccentBrush", SystemSounds.Asterisk)
        };
        Symbol.Text = glyph;
        Symbol.SetResourceReference(ForegroundProperty, brush);

        if (buttons == MessageBoxButton.OK)
            AddButton("OK", MessageBoxResult.OK, def, cancel: true);
        else
        {
            AddButton(Loc.T("Common.Yes"), MessageBoxResult.Yes, def);
            AddButton(Loc.T("Common.No"), MessageBoxResult.No, def, cancel: buttons == MessageBoxButton.YesNo);
            if (buttons == MessageBoxButton.YesNoCancel)
                AddButton(Loc.T("Common.Cancel"), MessageBoxResult.Cancel, def, cancel: true);
        }

        Loaded += (_, _) => sound.Play();
        // Ctrl+C copies the text, as in the message boxes of Windows
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.C || Keyboard.Modifiers != ModifierKeys.Control) return;
            try { Clipboard.SetText(MessageText.Text); } catch { /* clipboard in use */ }
        };
    }

    private void AddButton(string text, MessageBoxResult result, MessageBoxResult def, bool cancel = false)
    {
        var button = new Button { Content = text, MinWidth = 92, IsCancel = cancel };
        if (Buttons.Children.Count > 0) button.Margin = new Thickness(8, 0, 0, 0);
        // Without a default the first button gets the focus
        if (result == def || (def == MessageBoxResult.None && Buttons.Children.Count == 0))
        {
            button.IsDefault = true;
            button.Style = (Style)FindResource("AccentButton");
            Loaded += (_, _) => button.Focus();
        }
        if (cancel) _result = result; // Esc and closing the window
        button.Click += (_, _) => { _result = result; DialogResult = true; };
        Buttons.Children.Add(button);
    }

    public static MessageBoxResult Show(Window? owner, string text, MessageBoxButton buttons, MessageBoxImage image,
        MessageBoxResult def)
    {
        var window = new MessageWindow(text, buttons, image, def);
        if (owner is { IsVisible: true }) window.Owner = owner;
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.ShowInTaskbar = true;
            window.Loaded += (_, _) => window.Activate();
        }
        window.ShowDialog();
        return window._result;
    }
}
