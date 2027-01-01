using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using HostsPal.Infrastructure;
using HostsPal.Models;
using HostsPal.Services;
using HostsPal.ViewModels;
using GroupItem = HostsPal.ViewModels.GroupItem;

namespace HostsPal.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly TrayIcon _tray;
    private bool _isEditing;
    private bool _closeConfirmed;
    /// <summary>Really exit instead of hiding in the notification area.</summary>
    private bool _exitRequested;

    public MainWindow()
    {
        InitializeComponent();
        _vm = new MainViewModel();
        DataContext = _vm;
        _vm.EntryAdded += OnEntryAdded;
        Loaded += OnLoaded;
        PreviewKeyDown += OnWindowPreviewKeyDown;
        // Take over the results of a background sync
        Activated += (_, _) => _vm.ReloadExternalChanges();
        RestorePlacement();
        foreach (var part in new FrameworkElement[] { Header, HeaderProtection, HeaderActions })
            part.SizeChanged += (_, _) => { if (!_fittingHeader) Dispatcher.BeginInvoke(FitHeader); };

        // Permanent icon in the notification area
        _tray = new TrayIcon();
        _tray.OpenRequested += ShowFromTray;
        _tray.ToggleRequested += () => _ = ToggleProtectionFromTrayAsync();
        _tray.PauseRequested += minutes => _ = PauseFromTrayAsync(minutes);
        _tray.UpdateRequested += () => _ = UpdateFromTrayAsync();
        _tray.ExitRequested += () => ExitApp(force: false);
        _tray.AboutRequested += AboutWindow.ShowWindow;
        _vm.Notify += text => { if (!IsVisible) _tray.ShowBalloon("HostsPal", text); };
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.ProtectionEnabled) or nameof(MainViewModel.IsBusy)
                or nameof(MainViewModel.SourceStats) or nameof(MainViewModel.Activity) or nameof(MainViewModel.ProtectionOffText))
                UpdateTray();
        };
        UpdateTray();
        Closed += (_, _) => { _pauseTimer?.Stop(); _tray.Dispose(); };
        Application.Current.SessionEnding += (_, _) => { SavePlacement(); _vm.SaveConfigNow(); };

        // Create the handle now, so a second start or the uninstaller can reach this instance
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);

        // Every start of HostsPal ends a pause
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            () => _ = ResumeProtectionAsync(atStart: true));
        // … and when a timed pause is over
        _pauseTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _pauseTimer.Tick += (_, _) => _ = ResumeProtectionAsync(atStart: false);
        _pauseTimer.Start();
    }

    private readonly System.Windows.Threading.DispatcherTimer _pauseTimer;

    private async Task ResumeProtectionAsync(bool atStart)
    {
        if (!await _vm.ResumeProtectionIfDueAsync(atStart) || IsVisible) return;
        int names = _vm.BlockedNames;
        _tray.ShowBalloon(Loc.T("Tray.ResumedTitle"), Loc.T("Tray.OnText", names, Math.Ceiling(DnsLoadMonitor.Estimate(names))));
    }

    private async Task PauseFromTrayAsync(int minutes)
    {
        if (await _vm.PauseProtectionAsync(minutes) && !IsVisible && _vm.Settings.BlockingPausedUntil is DateTime until)
            _tray.ShowBalloon(Loc.T("Tray.PausedTitle"), Loc.T("Tray.PausedText", until));
    }

    private bool _fittingHeader;

    /// <summary>Not enough room in the header: first the text of the "pending" note goes, then the one of the update button.</summary>
    private void FitHeader()
    {
        if (_fittingHeader) return;
        _fittingHeader = true; // the layout passes below raise SizeChanged again
        try
        {
            PendingLabel.Visibility = Visibility.Visible;
            UpdateListsButton.Content = Loc.T("Header.UpdateAndApply");
            if (!Fits()) PendingLabel.Visibility = Visibility.Collapsed;
            if (!Fits()) UpdateListsButton.Content = null;
            Header.InvalidateMeasure();
            UpdateLayout();
        }
        finally { _fittingHeader = false; }

        bool Fits()
        {
            UpdateLayout();
            HeaderActions.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return HeaderTitle.DesiredSize.Width + HeaderProtection.DesiredSize.Width + HeaderActions.DesiredSize.Width <= Header.ActualWidth;
        }
    }

    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    // --- Notification area ---
    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == (int)SingleInstance.ShowMessage)
        {
            ShowFromTray();
            handled = true;
        }
        else if (msg == (int)SingleInstance.ExitMessage)
        {
            ExitApp(force: true);
            handled = true;
        }
        return 0;
    }

    private void UpdateTray()
    {
        var state = _vm.HasActivity ? _vm.Activity
            : _vm.ProtectionEnabled ? Loc.T("Tray.TipOn", _vm.BlockedNames)
            : _vm.Settings.BlockingPausedUntil is DateTime until ? Loc.T("Tray.TipPausedUntil", until)
            : Loc.T("Tray.TipOff");
        _tray.Update(_vm.ProtectionEnabled, _vm.IsBusy || !_vm.CanWriteHosts, "HostsPal – " + state);
    }

    public void ShowFromTray()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        // Works also while another app has the focus
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void HideToTray()
    {
        SavePlacement();
        _vm.SaveConfigNow();
        Hide();
        if (!_vm.Settings.TrayHintShown)
        {
            _vm.Settings.TrayHintShown = true;
            _vm.SaveConfigNow();
            _tray.ShowBalloon("HostsPal", Loc.T("Tray.StillRunning"));
        }
    }

    private async Task ToggleProtectionFromTrayAsync()
    {
        bool target = !_vm.ProtectionEnabled;
        if (!await _vm.SetProtectionAsync(target) || IsVisible) return;
        if (target)
        {
            int names = _vm.BlockedNames;
            _tray.ShowBalloon(Loc.T("Tray.OnTitle"), Loc.T("Tray.OnText", names, Math.Ceiling(DnsLoadMonitor.Estimate(names))));
        }
        else
        {
            _tray.ShowBalloon(Loc.T("Tray.OffTitle"), Loc.T("Tray.OffText"));
        }
    }

    private async Task UpdateFromTrayAsync()
    {
        await _vm.UpdateAndApplyAsync();
        if (!IsVisible) _tray.ShowBalloon("HostsPal", _vm.StatusText);
    }

    /// <param name="force">Exit without asking.</param>
    public void ExitApp(bool force)
    {
        _exitRequested = true;
        if (force) _closeConfirmed = true;
        else if (_vm.PendingChanges && _vm.CanWriteHosts) ShowFromTray(); // the question needs the window
        Close();
    }

    // --- Window position ---
    private void RestorePlacement()
    {
        if (_vm.Settings.Window is not { Width: > 0, Height: > 0 } p) return;
        // Only if the window would still be visible, e.g. after a monitor change
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var rect = new Rect(p.Left, p.Top, Math.Max(MinWidth, p.Width), Math.Max(MinHeight, p.Height));
        if (!screen.IntersectsWith(new Rect(rect.Left + 50, rect.Top, Math.Max(1, rect.Width - 100), 40))) return;

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = rect.Left;
        Top = rect.Top;
        Width = rect.Width;
        Height = rect.Height;
        if (p.Maximized) WindowState = WindowState.Maximized;
    }

    private void SavePlacement()
    {
        var b = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (b.IsEmpty || b.Width <= 0) return;
        _vm.Settings.Window = new WindowPlacement
        {
            Left = b.Left, Top = b.Top, Width = b.Width, Height = b.Height,
            Maximized = WindowState == WindowState.Maximized
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateService.CleanupOldVersions();
        if (InstallService.IsRunningInstalledCopy && Admin.IsAdministrator())
            InstallService.UpdateRegistration(AppState.Version);

        if (ConfigService.LoadWarning is { } warning)
            Dialogs.Warn(warning);

        if (AppState.ElevationDeclined)
            _vm.SetStatus(Loc.T("Status.ElevationDeclined"));

        // First start: offer the existing entries
        if (_vm.IsFirstRun && _vm.Entries.Count == 0 && HostsFileService.Exists)
            _vm.ImportFromHosts(askIfEmpty: false);

        if (_vm.IsFirstRun)
            _vm.OfferFirstRunSetup();

        await _vm.CheckForUpdatesOnStartAsync();
    }

    // --- Keyboard ---
    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Tabs.SelectedItem = EntriesTab;
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SearchBox.IsKeyboardFocusWithin && SearchBox.Text.Length > 0)
        {
            SearchBox.Clear();
            e.Handled = true;
        }
    }

    private void EntriesGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_isEditing) return;
        switch (e.Key)
        {
            case Key.Space:
                Execute(_vm.ToggleEntriesCommand);
                e.Handled = true;
                break;
            case Key.Delete:
                Execute(_vm.DeleteEntriesCommand);
                e.Handled = true;
                break;
            case Key.Enter:
                Execute(_vm.EditEntryCommand);
                e.Handled = true;
                break;
        }
    }

    private static void Execute(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }

    // --- Selection and editing ---
    private void EntriesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _vm.SelectedEntries = EntriesGrid.SelectedItems.OfType<HostEntry>().ToList();
        CommandManager.InvalidateRequerySuggested();
    }

    private void SourcesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _vm.SelectedSources = SourcesGrid.SelectedItems.OfType<RemoteSource>().ToList();
        CommandManager.InvalidateRequerySuggested();
    }

    private void EntriesGrid_BeginningEdit(object? sender, DataGridBeginningEditEventArgs e) => _isEditing = true;

    private void EntriesGrid_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        _isEditing = false;
        if (e.Column.SortMemberPath == nameof(HostEntry.Group))
            Dispatcher.BeginInvoke(_vm.RefreshGroups);
    }

    /// <summary>The checkbox switches all selected entries.</summary>
    private void EntryCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: HostEntry entry }) return;
        if (EntriesGrid.SelectedItems.Count > 1 && EntriesGrid.SelectedItems.Contains(entry))
        {
            foreach (var item in EntriesGrid.SelectedItems.OfType<HostEntry>())
                item.Enabled = entry.Enabled;
        }
    }

    private void GroupCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: GroupItem item })
            _vm.ToggleGroup(item);
    }

    private void GroupCombo_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is ComboBox combo) combo.Focus();
    }

    /// <summary>A right-click selects the row before the context menu opens.</summary>
    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        var row = FindParent<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row == null || row.IsSelected) return;
        grid.SelectedItems.Clear();
        row.IsSelected = true;
        row.Focus();
    }

    private void SourcesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindParent<DataGridRow>(e.OriginalSource as DependencyObject) != null &&
            FindParent<CheckBox>(e.OriginalSource as DependencyObject) == null)
            _vm.OpenSelectedSource();
    }

    private void OnEntryAdded(HostEntry entry)
    {
        Tabs.SelectedItem = EntriesTab;
        if (!_vm.EntriesView.Contains(entry))
        {
            _vm.SearchText = "";
            _vm.SelectedGroup = _vm.GroupItems[0];
        }
        EntriesGrid.SelectedItem = entry;
        EntriesGrid.ScrollIntoView(entry);
    }

    private static T? FindParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T t) return t;
            child = child is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(child)
                : LogicalTreeHelper.GetParent(child);
        }
        return null;
    }

    private void About_Click(object sender, RoutedEventArgs e) => AboutWindow.ShowWindow();

    private void Hyperlink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch { /* no browser */ }
        e.Handled = true;
    }

    // --- Closing ---
    protected override async void OnClosing(CancelEventArgs e)
    {
        // Close button: keep running in the notification area
        if (!_exitRequested && !_vm.IsRestarting && _vm.Settings.CloseToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        SavePlacement();
        if (_closeConfirmed || _vm.IsRestarting || !_vm.PendingChanges || !_vm.CanWriteHosts)
        {
            _vm.SaveConfigNow();
            base.OnClosing(e);
            return;
        }

        var answer = Dialogs.YesNoCancel(Loc.T("Msg.CloseUnsaved"));
        if (answer == MessageBoxResult.Cancel)
        {
            e.Cancel = true;
            _exitRequested = false;
            return;
        }
        if (answer == MessageBoxResult.No)
        {
            _vm.SaveConfigNow();
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        if (await _vm.ApplyAsync())
        {
            _closeConfirmed = true;
            _exitRequested = true;
            Close();
        }
        else
        {
            _exitRequested = false;
        }
    }
}
