using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using HostsPal.Infrastructure;
using HostsPal.Models;
using HostsPal.Services;
using HostsPal.Views;

namespace HostsPal.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private const int PreviewMaxLines = 5000;

    private readonly DispatcherTimer _saveTimer;
    private bool _groupRefreshQueued;
    private bool _loading;
    private DateTime _lastOwnSave = ConfigService.LastWriteTime;

    // --- State ---
    private string _searchText = "";
    private GroupItem? _selectedGroup;
    private string _whitelistText = "";
    private BackupInfo? _selectedBackup;
    private string _backupPreview = "";
    private string _hostsPreview = "";
    private string _hostsPreviewInfo = "";
    private bool _isBusy;
    private string _statusText = Loc.T("Common.Ready");
    private bool _pendingChanges;
    private string _taskStatus = "";
    private bool _taskExists;

    public MainViewModel()
    {
        _loading = true;
        Config = ConfigService.Load(out bool isNew);
        IsFirstRun = isNew;

        Entries = new ObservableCollection<HostEntry>(Config.Entries);
        Sources = new ObservableCollection<RemoteSource>(Config.Sources);
        _whitelistText = string.Join(Environment.NewLine, Config.Whitelist);

        EntriesView = CollectionViewSource.GetDefaultView(Entries);
        EntriesView.Filter = FilterEntry;

        GroupItems.Add(new GroupItem(GroupKind.All, ""));
        GroupItems.Add(new GroupItem(GroupKind.Ungrouped, ""));
        _selectedGroup = GroupItems[0];

        LanguageOptions = new[] { new Option<string>(Loc.Auto, Loc.T("Settings.LanguageSystem")) }
            .Concat(Loc.Languages.Select(l => new Option<string>(l.Code, l.NativeName)))
            .ToList();

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveConfigNow(); };

        Entries.CollectionChanged += OnEntriesCollectionChanged;
        foreach (var e in Entries) e.PropertyChanged += OnEntryPropertyChanged;
        Sources.CollectionChanged += OnSourcesCollectionChanged;
        foreach (var s in Sources) s.PropertyChanged += OnSourcePropertyChanged;
        Settings.PropertyChanged += OnSettingsPropertyChanged;

        CreateCommands();
        RefreshGroups();
        RefreshBackups();
        ReloadHostsPreview();
        RefreshTaskStatus();
        _loading = false;

        if (isNew) SaveConfigNow();
    }

    // --- Properties ---
    public AppConfig Config { get; }
    public AppSettings Settings => Config.Settings;
    public bool IsFirstRun { get; }

    public ObservableCollection<HostEntry> Entries { get; }
    public ICollectionView EntriesView { get; }
    public ObservableCollection<GroupItem> GroupItems { get; } = new();
    public ObservableCollection<string> GroupNames { get; } = new();
    public ObservableCollection<RemoteSource> Sources { get; }
    public ObservableCollection<BackupInfo> Backups { get; } = new();

    public List<HostEntry> SelectedEntries { get; set; } = new();
    public List<RemoteSource> SelectedSources { get; set; } = new();

    public IReadOnlyList<Option<int>> SyncIntervalOptions { get; } = new[]
    {
        new Option<int>(6, Loc.T("Sync.Every6h")),
        new Option<int>(12, Loc.T("Sync.Every12h")),
        new Option<int>(24, Loc.T("Sync.Every24h")),
        new Option<int>(48, Loc.T("Sync.Every2d")),
        new Option<int>(168, Loc.T("Sync.Weekly"))
    };

    public IReadOnlyList<Option<string>> LanguageOptions { get; }

    /// <summary>UI language; takes effect after a restart.</summary>
    public string SelectedLanguage
    {
        get => Settings.Language;
        set
        {
            if (value == Settings.Language) return;
            Settings.Language = value;
            OnPropertyChanged();
            SaveConfigNow();
            if (Loc.Resolve(value) != Loc.Language && Dialogs.Confirm(Loc.T("Msg.LanguageRestart")))
                Restart();
        }
    }

    public IReadOnlyList<Option<string>> ThemeOptions { get; } = new[]
    {
        new Option<string>(Theme.Auto, Loc.T("Settings.ThemeSystem")),
        new Option<string>(Theme.Light, Loc.T("Settings.ThemeLight")),
        new Option<string>(Theme.Dark, Loc.T("Settings.ThemeDark"))
    };

    public string SelectedTheme
    {
        get => Settings.Theme;
        set
        {
            if (value == Settings.Theme) return;
            Settings.Theme = value;
            OnPropertyChanged();
            Theme.Apply(value);
        }
    }

    // --- Program updates ---
    private UpdateInfo? _availableUpdate;
    private string _updateStatus = "";

    public UpdateInfo? AvailableUpdate
    {
        get => _availableUpdate;
        private set { if (SetField(ref _availableUpdate, value)) OnPropertyChanged(nameof(HasUpdate)); }
    }

    public bool HasUpdate => AvailableUpdate != null;
    public string UpdateStatus { get => _updateStatus; private set => SetField(ref _updateStatus, value); }
    public string CurrentVersionText => Loc.T("Updates.Current", UpdateService.CurrentVersion.ToString(3));

    public bool IsAdmin { get; } = Admin.IsAdministrator();
    public bool CanWriteHosts => IsAdmin || AppPaths.IsCustomHostsPath;
    public bool ShowAdminBanner => !CanWriteHosts;
    public string HostsPath => AppPaths.HostsPath;
    public string WindowTitle => $"HostsPal {AppState.Version} – Hosts Manager" + (CanWriteHosts ? "" : " " + Loc.T("Admin.TitleSuffix"));

    public string DataPath => AppPaths.DataDir;
    public string ConfigPath => AppPaths.ConfigFile;
    public bool IsInstalled => InstallService.IsInstalled;
    public bool CanInstall => !InstallService.IsRunningInstalledCopy;
    public string InstallStatus => InstallService.IsRunningInstalledCopy
        ? Loc.T("Install.StatusInstalled", InstallService.InstallDir)
        : InstallService.IsInstalled
            ? Loc.T("Install.StatusOtherCopy", InstallService.InstallDir, AppPaths.ExeDir)
            : Loc.T("Install.StatusNotInstalled", AppPaths.ExeDir);
    public string DataLocationText => Loc.T(AppPaths.IsPortable ? "Data.LocationPortable" : "Data.LocationShared");
    public string BackupPath => AppPaths.BackupDir;
    public string CachePath => AppPaths.CacheDir;
    public string LogPath => Logger.LogFile;
    public string SilentCommand => $"\"{AppPaths.ExePath}\" --silent-update";

    public string SearchText
    {
        get => _searchText;
        set { if (SetField(ref _searchText, value)) RefreshView(); }
    }

    public GroupItem? SelectedGroup
    {
        get => _selectedGroup;
        set { if (SetField(ref _selectedGroup, value)) RefreshView(); }
    }

    public string WhitelistText
    {
        get => _whitelistText;
        set
        {
            if (!SetField(ref _whitelistText, value)) return;
            Config.Whitelist = (value ?? "").Replace("\r\n", "\n").Split('\n')
                .Select(l => l.TrimEnd()).ToList();
            while (Config.Whitelist.Count > 0 && Config.Whitelist[^1].Length == 0)
                Config.Whitelist.RemoveAt(Config.Whitelist.Count - 1);
            OnPropertyChanged(nameof(WhitelistInfo));
            MarkChanged();
        }
    }

    public string WhitelistInfo => Loc.T("Whitelist.Info", new WhitelistMatcher(Config.Whitelist).Count);

    public BackupInfo? SelectedBackup
    {
        get => _selectedBackup;
        set { if (SetField(ref _selectedBackup, value)) LoadBackupPreview(); }
    }

    public string BackupPreview { get => _backupPreview; private set => SetField(ref _backupPreview, value); }
    public string HostsPreview { get => _hostsPreview; private set => SetField(ref _hostsPreview, value); }
    public string HostsPreviewInfo { get => _hostsPreviewInfo; private set => SetField(ref _hostsPreviewInfo, value); }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetField(ref _isBusy, value)) return;
            CommandManager.InvalidateRequerySuggested();
            OnPropertyChanged(nameof(CanToggleProtection));
        }
    }

    public string StatusText { get => _statusText; private set => SetField(ref _statusText, value); }

    public void SetStatus(string text) => StatusText = text;

    public bool PendingChanges
    {
        get => _pendingChanges;
        private set { if (SetField(ref _pendingChanges, value)) CommandManager.InvalidateRequerySuggested(); }
    }

    public string TaskStatus { get => _taskStatus; private set => SetField(ref _taskStatus, value); }
    public bool TaskExists { get => _taskExists; private set => SetField(ref _taskExists, value); }

    public string EntryStats
    {
        get
        {
            int active = Entries.Count(e => e.Enabled);
            int invalid = Entries.Count(e => !e.IsValid);
            return Loc.T("Stats.Entries", Entries.Count, active) + (invalid > 0 ? Loc.T("Stats.Invalid", invalid) : "");
        }
    }

    public string SourceStats
    {
        get
        {
            var active = Sources.Where(s => s.Enabled).ToList();
            int names = active.Sum(s => s.EntryCount);
            var text = Loc.T("Stats.Sources", active.Count, Sources.Count, names,
                Math.Ceiling(DnsLoadMonitor.Estimate(names + Entries.Count)));
            bool spread = Settings.SpreadBlockIps && Settings.UseZeroIp;
            return spread || names < 10_000 ? text : text + " " + Loc.T("Stats.EstNoSpread");
        }
    }

    public string LastAppliedText =>
        Settings.LastApplied is DateTime d ? Loc.T("Header.LastApplied", d) : Loc.T("Header.NeverApplied");

    // --- Commands ---
    public ICommand AddEntryCommand { get; private set; } = null!;
    public ICommand EditEntryCommand { get; private set; } = null!;
    public ICommand DeleteEntriesCommand { get; private set; } = null!;
    public ICommand EnableEntriesCommand { get; private set; } = null!;
    public ICommand DisableEntriesCommand { get; private set; } = null!;
    public ICommand ToggleEntriesCommand { get; private set; } = null!;
    public ICommand AssignGroupCommand { get; private set; } = null!;
    public ICommand DuplicateEntriesCommand { get; private set; } = null!;
    public ICommand CopyEntriesCommand { get; private set; } = null!;
    public ICommand ImportFromHostsCommand { get; private set; } = null!;

    public ICommand NewGroupCommand { get; private set; } = null!;
    public ICommand RenameGroupCommand { get; private set; } = null!;
    public ICommand DeleteGroupCommand { get; private set; } = null!;
    public ICommand EnableGroupCommand { get; private set; } = null!;
    public ICommand DisableGroupCommand { get; private set; } = null!;

    public ICommand AddSourceCommand { get; private set; } = null!;
    public ICommand EditSourceCommand { get; private set; } = null!;
    public ICommand RemoveSourceCommand { get; private set; } = null!;
    public ICommand UpdateSelectedSourcesCommand { get; private set; } = null!;
    public ICommand UpdateAllSourcesCommand { get; private set; } = null!;
    public ICommand UpdateAndApplyCommand { get; private set; } = null!;
    public ICommand ApplyCommand { get; private set; } = null!;

    public ICommand RefreshBackupsCommand { get; private set; } = null!;
    public ICommand CreateBackupCommand { get; private set; } = null!;
    public ICommand RestoreBackupCommand { get; private set; } = null!;
    public ICommand DeleteBackupCommand { get; private set; } = null!;

    public ICommand ReloadHostsCommand { get; private set; } = null!;
    public ICommand GeneratedPreviewCommand { get; private set; } = null!;
    public ICommand OpenHostsInEditorCommand { get; private set; } = null!;
    public ICommand RestoreDefaultHostsCommand { get; private set; } = null!;
    public ICommand OpenFolderCommand { get; private set; } = null!;

    public ICommand CreateTaskCommand { get; private set; } = null!;
    public ICommand RemoveTaskCommand { get; private set; } = null!;
    public ICommand RunTaskCommand { get; private set; } = null!;
    public ICommand RestartAsAdminCommand { get; private set; } = null!;
    public ICommand InstallCommand { get; private set; } = null!;
    public ICommand UninstallCommand { get; private set; } = null!;
    public ICommand CheckUpdatesCommand { get; private set; } = null!;
    public ICommand InstallUpdateCommand { get; private set; } = null!;
    public ICommand ExportConfigCommand { get; private set; } = null!;
    public ICommand ImportConfigCommand { get; private set; } = null!;

    private void CreateCommands()
    {
        bool HasEntrySelection() => SelectedEntries.Count > 0;
        bool HasSourceSelection() => SelectedSources.Count > 0;
        bool NotBusy() => !IsBusy;

        AddEntryCommand = new RelayCommand(AddEntry);
        EditEntryCommand = new RelayCommand(EditEntry, () => SelectedEntries.Count == 1);
        DeleteEntriesCommand = new RelayCommand(DeleteEntries, HasEntrySelection);
        EnableEntriesCommand = new RelayCommand(() => SetEnabled(SelectedEntries, true), HasEntrySelection);
        DisableEntriesCommand = new RelayCommand(() => SetEnabled(SelectedEntries, false), HasEntrySelection);
        ToggleEntriesCommand = new RelayCommand(ToggleSelected, HasEntrySelection);
        AssignGroupCommand = new RelayCommand(AssignGroup, HasEntrySelection);
        DuplicateEntriesCommand = new RelayCommand(DuplicateEntries, HasEntrySelection);
        CopyEntriesCommand = new RelayCommand(CopyEntries, HasEntrySelection);
        ImportFromHostsCommand = new RelayCommand(() => ImportFromHosts(askIfEmpty: true));

        NewGroupCommand = new RelayCommand(NewGroup);
        RenameGroupCommand = new RelayCommand(RenameGroup, () => SelectedGroup?.IsNamed == true);
        DeleteGroupCommand = new RelayCommand(DeleteGroup, () => SelectedGroup?.IsNamed == true);
        EnableGroupCommand = new RelayCommand(() => SetGroupEnabled(SelectedGroup, true), () => SelectedGroup != null);
        DisableGroupCommand = new RelayCommand(() => SetGroupEnabled(SelectedGroup, false), () => SelectedGroup != null);

        AddSourceCommand = new AsyncRelayCommand(AddSourceAsync, NotBusy);
        EditSourceCommand = new RelayCommand(EditSource, () => SelectedSources.Count == 1);
        RemoveSourceCommand = new RelayCommand(RemoveSources, HasSourceSelection);
        UpdateSelectedSourcesCommand = new AsyncRelayCommand(() => UpdateSourcesAsync(SelectedSources.ToList()),
            () => NotBusy() && HasSourceSelection());
        UpdateAllSourcesCommand = new AsyncRelayCommand(
            () => UpdateSourcesAsync(Sources.Where(s => s.Enabled).ToList()), NotBusy);
        UpdateAndApplyCommand = new AsyncRelayCommand(UpdateAndApplyAsync, NotBusy);
        // Only when there is something to write
        ApplyCommand = new AsyncRelayCommand(() => ApplyAsync(), () => NotBusy() && (PendingChanges || Settings.LastApplied == null));

        RefreshBackupsCommand = new RelayCommand(RefreshBackups);
        CreateBackupCommand = new RelayCommand(CreateBackupNow);
        RestoreBackupCommand = new RelayCommand(RestoreBackup, () => SelectedBackup != null && NotBusy());
        DeleteBackupCommand = new RelayCommand(DeleteBackup, () => SelectedBackup != null);

        ReloadHostsCommand = new RelayCommand(ReloadHostsPreview);
        GeneratedPreviewCommand = new AsyncRelayCommand(ShowGeneratedPreviewAsync, NotBusy);
        OpenHostsInEditorCommand = new RelayCommand(() => StartProcess("notepad.exe", $"\"{AppPaths.HostsPath}\""));
        RestoreDefaultHostsCommand = new RelayCommand(RestoreDefaultHosts, NotBusy);
        OpenFolderCommand = new RelayCommand(p => OpenFolder(p as string));

        CreateTaskCommand = new RelayCommand(CreateTask);
        RemoveTaskCommand = new RelayCommand(RemoveTask, () => TaskExists);
        PauseCommand = new RelayCommand(p => _ = PauseProtectionAsync(int.Parse(p?.ToString() ?? "5")), _ => CanToggleProtection);
        RunTaskCommand = new AsyncRelayCommand(RunSilentNowAsync, () => NotBusy() && CanWriteHosts);
        RestartAsAdminCommand = new RelayCommand(RestartAsAdmin);
        InstallCommand = new RelayCommand(Install, () => CanInstall && IsAdmin);
        UninstallCommand = new RelayCommand(Uninstall, () => IsInstalled && IsAdmin);
        CheckUpdatesCommand = new AsyncRelayCommand(() => CheckForUpdatesAsync(interactive: true), NotBusy);
        InstallUpdateCommand = new AsyncRelayCommand(InstallUpdateAsync, () => NotBusy() && HasUpdate && CanWriteHosts);
        ExportConfigCommand = new RelayCommand(ExportConfig);
        ImportConfigCommand = new RelayCommand(ImportConfig);
    }

    // --- Change tracking ---
    private void OnEntriesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null) foreach (HostEntry x in e.OldItems) x.PropertyChanged -= OnEntryPropertyChanged;
        if (e.NewItems != null) foreach (HostEntry x in e.NewItems) x.PropertyChanged += OnEntryPropertyChanged;
        MarkChanged();
        QueueGroupRefresh();
    }

    private void OnEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HostEntry.IsValid)) return;
        MarkChanged();
        if (e.PropertyName is nameof(HostEntry.Enabled) or nameof(HostEntry.Group)) QueueGroupRefresh();
        OnPropertyChanged(nameof(EntryStats));
    }

    private void OnSourcesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null) foreach (RemoteSource x in e.OldItems) x.PropertyChanged -= OnSourcePropertyChanged;
        if (e.NewItems != null) foreach (RemoteSource x in e.NewItems) x.PropertyChanged += OnSourcePropertyChanged;
        MarkChanged();
        OnPropertyChanged(nameof(SourceStats));
    }

    private void OnSourcePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(RemoteSource.Enabled):
            case nameof(RemoteSource.Url):
                MarkChanged();
                break;
            case nameof(RemoteSource.IsUpdating):
            case nameof(RemoteSource.StatusText):
            case nameof(RemoteSource.HasError):
                return;
            default:
                ScheduleSave(); // status change only → just save
                break;
        }
        OnPropertyChanged(nameof(SourceStats));
    }

    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.BlockingEnabled)) OnPropertyChanged(nameof(ProtectionEnabled));
        if (e.PropertyName is nameof(AppSettings.BlockingEnabled) or nameof(AppSettings.BlockingPausedUntil))
            OnPropertyChanged(nameof(ProtectionOffText));
        if (e.PropertyName is nameof(AppSettings.BlockIp) or nameof(AppSettings.CompactMode) or nameof(AppSettings.SpreadBlockIps)
            or nameof(AppSettings.BlockingEnabled))
        {
            MarkChanged();
            OnPropertyChanged(nameof(SourceStats));
        }
        else
            ScheduleSave();
        if (e.PropertyName == nameof(AppSettings.LastApplied)) OnPropertyChanged(nameof(LastAppliedText));
    }

    private void MarkChanged()
    {
        if (_loading) return;
        PendingChanges = true;
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        if (_loading) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Saves the UI state to config.json.</summary>
    public void SaveConfigNow()
    {
        _saveTimer.Stop();
        SyncConfig();
        try
        {
            ConfigService.Save(Config);
            _lastOwnSave = ConfigService.LastWriteTime;
        }
        catch (Exception ex)
        {
            StatusText = Loc.T("Msg.ConfigSaveFailed", ex.Message);
            Logger.Error(ex.ToString());
        }
    }

    private void SyncConfig()
    {
        Config.Entries = Entries.ToList();
        Config.Sources = Sources.ToList();
        foreach (var name in Entries.Select(e => e.Group).Where(g => g.Length > 0))
        {
            if (!Config.Groups.Contains(name, StringComparer.OrdinalIgnoreCase))
                Config.Groups.Add(name);
        }
    }

    // --- Filter & groups ---
    private bool FilterEntry(object o)
    {
        if (o is not HostEntry e) return false;
        if (SelectedGroup != null && !SelectedGroup.Matches(e.Group)) return false;

        var s = SearchText?.Trim();
        if (string.IsNullOrEmpty(s)) return true;
        return e.Host.Contains(s, StringComparison.OrdinalIgnoreCase)
               || e.Ip.Contains(s, StringComparison.OrdinalIgnoreCase)
               || e.Comment.Contains(s, StringComparison.OrdinalIgnoreCase)
               || e.Group.Contains(s, StringComparison.OrdinalIgnoreCase);
    }

    public void RefreshView()
    {
        try { EntriesView.Refresh(); }
        catch (InvalidOperationException)
        {
            // Not possible while a cell is being edited – try again later.
            Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                try { EntriesView.Refresh(); } catch (InvalidOperationException) { }
            });
        }
    }

    private void QueueGroupRefresh()
    {
        if (_groupRefreshQueued) return;
        _groupRefreshQueued = true;
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _groupRefreshQueued = false;
            RefreshGroups();
        });
    }

    /// <summary>Updates the group list without losing the selection.</summary>
    public void RefreshGroups()
    {
        var names = new List<string>();
        foreach (var g in Config.Groups.Concat(Entries.Select(e => e.Group)))
        {
            if (g.Length > 0 && !names.Contains(g, StringComparer.OrdinalIgnoreCase)) names.Add(g);
        }

        for (int i = GroupItems.Count - 1; i >= 2; i--)
        {
            if (!names.Contains(GroupItems[i].Name, StringComparer.OrdinalIgnoreCase))
            {
                if (SelectedGroup == GroupItems[i]) SelectedGroup = GroupItems[0];
                GroupItems.RemoveAt(i);
            }
        }
        for (int i = 0; i < names.Count; i++)
        {
            var idx = i + 2;
            var existing = GroupItems.Skip(2).FirstOrDefault(g => string.Equals(g.Name, names[i], StringComparison.Ordinal));
            if (existing == null)
                GroupItems.Insert(Math.Min(idx, GroupItems.Count), new GroupItem(GroupKind.Named, names[i]));
            else if (GroupItems.IndexOf(existing) != idx)
                GroupItems.Move(GroupItems.IndexOf(existing), idx);
        }

        foreach (var item in GroupItems)
        {
            int total = 0, active = 0;
            foreach (var e in Entries)
            {
                if (!item.Matches(e.Group)) continue;
                total++;
                if (e.Enabled) active++;
            }
            item.Total = total;
            item.Active = active;
        }

        for (int i = GroupNames.Count - 1; i >= 0; i--)
            if (!names.Contains(GroupNames[i], StringComparer.Ordinal)) GroupNames.RemoveAt(i);
        foreach (var n in names)
            if (!GroupNames.Contains(n)) GroupNames.Add(n);

        OnPropertyChanged(nameof(EntryStats));
    }

    /// <summary>Mixed/off → all on, all on → all off.</summary>
    public void ToggleGroup(GroupItem item)
    {
        bool enable = item.Active < item.Total;
        SetGroupEnabled(item, enable);
        item.Notify();
    }

    private void SetGroupEnabled(GroupItem? item, bool enabled)
    {
        if (item == null) return;
        SetEnabled(Entries.Where(e => item.Matches(e.Group)).ToList(), enabled);
        StatusText = Loc.T(enabled ? "Status.GroupEnabled" : "Status.GroupDisabled", item.DisplayName);
    }

    // --- Own entries ---
    public event Action<HostEntry>? EntryAdded;

    private string DefaultGroupForNew => SelectedGroup?.IsNamed == true ? SelectedGroup.Name : "";

    private void AddEntry()
    {
        var dlg = new EntryDialog(new HostEntry { Group = DefaultGroupForNew }, GroupNames, isNew: true)
        {
            Owner = Dialogs.Owner
        };
        if (dlg.ShowDialog() != true) return;

        var existing = new HashSet<string>(Entries.Select(e => e.Ip + " " + e.Host), StringComparer.OrdinalIgnoreCase);
        var added = new List<HostEntry>();
        var skipped = new List<string>();
        foreach (var e in dlg.Result)
        {
            if (!existing.Add(e.Ip + " " + e.Host)) { skipped.Add(e.Host); continue; }
            Entries.Add(e);
            added.Add(e);
        }
        EnsureGroup(dlg.Result.FirstOrDefault()?.Group);
        if (skipped.Count > 0)
            Dialogs.Info(Loc.T("Msg.SkippedDuplicates", string.Join("\n", skipped.Take(20))));
        if (added.Count > 0)
        {
            StatusText = Loc.T("Status.EntriesAdded", added.Count);
            EntryAdded?.Invoke(added[^1]);
        }
    }

    private void EditEntry()
    {
        var entry = SelectedEntries.FirstOrDefault();
        if (entry == null) return;
        var dlg = new EntryDialog(entry.Clone(), GroupNames, isNew: false) { Owner = Dialogs.Owner };
        if (dlg.ShowDialog() != true || dlg.Result.Count == 0) return;
        entry.CopyFrom(dlg.Result[0]);
        EnsureGroup(entry.Group);
        RefreshView();
    }

    private void DeleteEntries()
    {
        var items = SelectedEntries.ToList();
        if (items.Count == 0) return;
        var text = items.Count == 1
            ? Loc.T("Msg.DeleteEntry", items[0].Host)
            : Loc.T("Msg.DeleteEntries", items.Count);
        if (!Dialogs.Confirm(text + "\n\n" + Loc.T("Msg.DeleteTip"))) return;
        foreach (var e in items) Entries.Remove(e);
        StatusText = Loc.T("Status.EntriesDeleted", items.Count);
    }

    private void SetEnabled(IEnumerable<HostEntry> entries, bool enabled)
    {
        foreach (var e in entries) e.Enabled = enabled;
    }

    private void ToggleSelected()
    {
        // Mixed selection → enable all, otherwise toggle.
        var items = SelectedEntries.ToList();
        bool target = !items.All(e => e.Enabled);
        SetEnabled(items, target);
    }

    private void AssignGroup()
    {
        var current = SelectedEntries.Select(e => e.Group).Distinct().Count() == 1 ? SelectedEntries[0].Group : "";
        var name = InputDialog.Ask(Loc.T("Dlg.AssignGroupTitle"),
            Loc.T("Dlg.AssignGroupPrompt", SelectedEntries.Count), current, GroupNames);
        if (name == null) return;
        foreach (var e in SelectedEntries) e.Group = name.Trim();
        EnsureGroup(name);
        RefreshView();
    }

    private void DuplicateEntries()
    {
        foreach (var e in SelectedEntries.ToList())
        {
            var copy = e.Clone();
            copy.Enabled = false;
            Entries.Insert(Entries.IndexOf(e) + 1, copy);
        }
        StatusText = Loc.T("Status.Duplicated");
    }

    private void CopyEntries()
    {
        var text = string.Join(Environment.NewLine, SelectedEntries.Select(e => e.ToHostsLine()));
        try { Clipboard.SetText(text); StatusText = Loc.T("Status.LinesCopied", SelectedEntries.Count); }
        catch (Exception ex) { StatusText = Loc.T("Status.ClipboardError", ex.Message); }
    }

    /// <summary>Imports entries from the current hosts file.</summary>
    public void ImportFromHosts(bool askIfEmpty)
    {
        var parsed = HostsParser.ParseOwnEntries(HostsFileService.ReadLines());
        var existing = new HashSet<string>(Entries.Select(e => e.Ip + " " + e.Host), StringComparer.OrdinalIgnoreCase);
        var newOnes = parsed.Where(e => existing.Add(e.Ip + " " + e.Host)).ToList();

        if (newOnes.Count == 0)
        {
            if (askIfEmpty) Dialogs.Info(Loc.T("Msg.ImportNone"));
            return;
        }

        int active = newOnes.Count(e => e.Enabled);
        var msg = Loc.T("Msg.ImportFound", newOnes.Count, active, newOnes.Count - active);
        if (newOnes.Count > 2000) msg += "\n\n" + Loc.T("Msg.ImportManyHint");
        if (!Dialogs.Confirm(msg)) return;

        foreach (var e in newOnes) Entries.Add(e);
        foreach (var g in newOnes.Select(e => e.Group).Distinct()) EnsureGroup(g);
        StatusText = Loc.T("Status.Imported", newOnes.Count);
    }

    private void EnsureGroup(string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (!Config.Groups.Contains(name, StringComparer.OrdinalIgnoreCase)) Config.Groups.Add(name);
        RefreshGroups();
    }

    // --- Groups ---
    private void NewGroup()
    {
        var name = InputDialog.Ask(Loc.T("Dlg.NewGroupTitle"), Loc.T("Dlg.NewGroupPrompt"), "");
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (Config.Groups.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            Dialogs.Info(Loc.T("Msg.GroupExists"));
            return;
        }
        Config.Groups.Add(name);
        RefreshGroups();
        SelectedGroup = GroupItems.FirstOrDefault(g => g.IsNamed && g.Name == name);
        ScheduleSave();
    }

    private void RenameGroup()
    {
        var item = SelectedGroup;
        if (item?.IsNamed != true) return;
        var name = InputDialog.Ask(Loc.T("Dlg.RenameGroupTitle"), Loc.T("Dlg.RenameGroupPrompt"), item.Name)?.Trim();
        if (string.IsNullOrEmpty(name) || name == item.Name) return;

        foreach (var e in Entries.Where(e => item.Matches(e.Group))) e.Group = name;
        int idx = Config.Groups.FindIndex(g => string.Equals(g, item.Name, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) Config.Groups[idx] = name; else Config.Groups.Add(name);
        Config.Groups = Config.Groups.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        RefreshGroups();
        SelectedGroup = GroupItems.FirstOrDefault(g => g.IsNamed && g.Name == name);
        MarkChanged();
    }

    private void DeleteGroup()
    {
        var item = SelectedGroup;
        if (item?.IsNamed != true) return;
        var members = Entries.Where(e => item.Matches(e.Group)).ToList();

        if (members.Count > 0)
        {
            var r = Dialogs.YesNoCancel(Loc.T("Msg.DeleteGroup", item.Name, members.Count));
            if (r == MessageBoxResult.Cancel) return;
            if (r == MessageBoxResult.Yes) foreach (var e in members) Entries.Remove(e);
            else foreach (var e in members) e.Group = "";
        }
        Config.Groups.RemoveAll(g => string.Equals(g, item.Name, StringComparison.OrdinalIgnoreCase));
        SelectedGroup = GroupItems[0];
        RefreshGroups();
        MarkChanged();
    }

    // --- Remote sources ---
    private async Task AddSourceAsync()
    {
        var dlg = new SourceDialog(new RemoteSource(), isNew: true, Sources.Select(s => s.Url)) { Owner = Dialogs.Owner };
        if (dlg.ShowDialog() != true) return;
        if (Sources.Any(s => string.Equals(s.Url, dlg.Source.Url, StringComparison.OrdinalIgnoreCase)))
        {
            Dialogs.Info(Loc.T("Msg.SourceExists"));
            return;
        }
        Sources.Add(dlg.Source);
        StatusText = Loc.T("Status.SourceAdded", dlg.Source.Name);
        if (dlg.Source.Enabled) await UpdateSourcesAsync([dlg.Source]);     // load it right away
    }

    private void EditSource()
    {
        var src = SelectedSources.FirstOrDefault();
        if (src == null) return;
        var copy = new RemoteSource { Name = src.Name, Url = src.Url, Enabled = src.Enabled };
        var dlg = new SourceDialog(copy, isNew: false) { Owner = Dialogs.Owner };
        if (dlg.ShowDialog() != true) return;

        bool urlChanged = !string.Equals(src.Url, copy.Url, StringComparison.Ordinal);
        src.Name = copy.Name;
        src.Url = copy.Url;
        src.Enabled = copy.Enabled;
        if (urlChanged)
        {
            SourceCache.Delete(src.Id);
            src.EntryCount = 0;
            src.HttpStatus = null;
            src.LastError = null;
            src.LastUpdate = null;
            src.ETag = null;
            src.LastModified = null;
        }
    }

    public void OpenSelectedSource()
    {
        if (SelectedSources.Count == 1) EditSource();
    }

    private void RemoveSources()
    {
        var items = SelectedSources.ToList();
        var text = items.Count == 1 ? Loc.T("Msg.RemoveSource", items[0].Name) : Loc.T("Msg.RemoveSources", items.Count);
        if (!Dialogs.Confirm(text)) return;
        foreach (var s in items)
        {
            Sources.Remove(s);
            SourceCache.Delete(s.Id);
        }
    }

    private async Task<bool> UpdateSourcesAsync(IReadOnlyList<RemoteSource> sources)
    {
        if (sources.Count == 0)
        {
            StatusText = Loc.T("Status.NoActiveSources");
            return true;
        }

        IsBusy = true;
        StatusText = Loc.T("Status.UpdatingSources", sources.Count);
        try
        {
            // Name resolution can stall after a large hosts file was written
            bool online = await NetworkCheck.WaitForInternetAsync(sources.Select(s => s.Url), 30,
                msg => { if (msg.StartsWith("Waiting")) StatusText = Loc.T("Status.WaitingForNetwork"); });
            StatusText = Loc.T("Status.UpdatingSources", sources.Count);
            var delays = online ? new[] { TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15) } : Array.Empty<TimeSpan>();

            using var updater = new SourceUpdater(Settings.HttpTimeoutSeconds);
            var results = await Task.WhenAll(sources.Select(s => updater.UpdateWithRetryAsync(s, delays, Logger.Info)));
            int ok = results.Count(r => r);
            int failed = results.Length - ok;
            StatusText = failed == 0
                ? Loc.T("Status.SourcesUpdated", ok, SourceStats)
                : Loc.T("Status.SourcesPartlyFailed", ok, failed);
            SaveConfigNow();
            PendingChanges = true;
            return failed == 0;
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(SourceStats));
        }
    }

    public async Task UpdateAndApplyAsync()
    {
        if (!EnsureCanWrite()) return;
        var active = Sources.Where(s => s.Enabled).ToList();
        await UpdateSourcesAsync(active);
        if (!await ApplyAsync(skipMissingCheck: true)) return;

        // Counts as a sync
        int ok = active.Count(s => !s.HasError);
        Settings.LastSyncRun = DateTime.Now;
        Settings.LastSyncResult = Loc.T("Sync.ResultManual", ok, active.Count);
        if (ok > 0 || active.Count == 0) Settings.LastSyncSuccess = DateTime.Now;
        SaveConfigNow();
    }

    // --- Protection on/off ---
    public bool ProtectionEnabled
    {
        get => Settings.BlockingEnabled;
        set => _ = SetProtectionAsync(value);
    }

    public bool CanToggleProtection => !IsBusy && CanWriteHosts;

    /// <summary>"Protection off" or "Protection off until 14:35".</summary>
    public string ProtectionOffText => Settings.BlockingPausedUntil is DateTime until
        ? Loc.T("Header.ProtectionOffUntil", until)
        : Loc.T("Header.ProtectionOff");

    public ICommand PauseCommand { get; private set; } = null!;

    /// <summary>Switches protection off for a few minutes.</summary>
    public async Task<bool> PauseProtectionAsync(int minutes)
    {
        var until = DateTime.Now.AddMinutes(minutes);
        if (!Settings.BlockingEnabled)
        {
            // already off: only set the end of the pause, no new write
            Settings.BlockingPausedUntil = until;
            SaveConfigNow();
            return true;
        }
        return await SetProtectionAsync(false, until);
    }

    /// <summary>Ends a pause that is over, at the start of HostsPal any pause; true if protection was switched on.</summary>
    public async Task<bool> ResumeProtectionIfDueAsync(bool atStart)
    {
        if (Settings.BlockingEnabled || IsBusy || !CanWriteHosts) return false;
        ReloadExternalChanges(); // the background sync may have switched it on already
        if (Settings.BlockingEnabled) return false;
        if (!atStart && !(Settings.BlockingPausedUntil is DateTime until && DateTime.Now >= until)) return false;

        Logger.Info(atStart ? "Protection switched on again at the start of HostsPal." : "Pause over – protection switched on again.");
        return await SetProtectionAsync(true);
    }

    private string _activity = "";

    /// <summary>What happens after a write, so a long load does not look like a hang.</summary>
    public string Activity
    {
        get => _activity;
        private set { if (SetField(ref _activity, value)) OnPropertyChanged(nameof(HasActivity)); }
    }

    public bool HasActivity => Activity.Length > 0;

    /// <summary>Names in the active lists, before removing duplicates.</summary>
    public int BlockedNames => Sources.Where(s => s.Enabled).Sum(s => s.EntryCount);

    /// <summary>Messages for the tray balloon while the window is hidden.</summary>
    public event Action<string>? Notify;

    private static bool WindowVisible => Application.Current?.MainWindow?.IsVisible == true;

    /// <summary>Switches the remote blocklists on or off and writes the hosts file.</summary>
    /// <param name="pausedUntil">End of a timed pause; null = until the next start.</param>
    public async Task<bool> SetProtectionAsync(bool enabled, DateTime? pausedUntil = null)
    {
        if (enabled == Settings.BlockingEnabled) return true;
        if (IsBusy || !EnsureCanWrite())
        {
            OnPropertyChanged(nameof(ProtectionEnabled));
            return false;
        }

        ReloadExternalChanges();
        bool pendingBefore = PendingChanges;
        var (untilBefore, atBefore) = (Settings.BlockingPausedUntil, Settings.BlockingPausedAt);
        Settings.BlockingPausedUntil = enabled ? null : pausedUntil;
        Settings.BlockingPausedAt = enabled ? null : DateTime.Now;
        Settings.BlockingEnabled = enabled;
        bool ok = await ApplyAsync(skipMissingCheck: true);
        if (ok)
        {
            Logger.Info(enabled ? "Protection switched on." : "Protection switched off – blocklists paused.");
        }
        else
        {
            Settings.BlockingEnabled = !enabled;
            (Settings.BlockingPausedUntil, Settings.BlockingPausedAt) = (untilBefore, atBefore);
            PendingChanges = pendingBefore;
            SaveConfigNow();
        }
        OnPropertyChanged(nameof(ProtectionEnabled));
        return ok;
    }

    // --- Apply ---
    private bool EnsureCanWrite()
    {
        if (CanWriteHosts) return true;
        if (Dialogs.Confirm(Loc.T("Msg.NeedAdmin")))
            RestartAsAdmin();
        return false;
    }

    /// <summary>Merges everything and writes the hosts file.</summary>
    public async Task<bool> ApplyAsync(bool skipMissingCheck = false)
    {
        if (!EnsureCanWrite()) return false;

        var invalid = Entries.Where(e => !e.IsValid).ToList();
        if (invalid.Count > 0 &&
            !Dialogs.Confirm(Loc.T("Msg.InvalidEntries", invalid.Count,
                string.Join("\n", invalid.Take(10).Select(e => $"{e.Ip} {e.Host}")))))
            return false;

        if (!skipMissingCheck)
        {
            var missing = Sources.Where(s => s.Enabled && !SourceCache.Exists(s.Id)).ToList();
            if (missing.Count > 0 &&
                Dialogs.Confirm(Loc.T("Msg.NeverDownloaded", missing.Count, string.Join("\n", missing.Select(m => "• " + m.Name)))))
                await UpdateSourcesAsync(missing);
        }

        SaveConfigNow();
        IsBusy = true;
        StatusText = Loc.T("Status.Writing");
        Activity = Loc.T("Activity.Writing");
        bool measuring = false;
        try
        {
            _dnsLoadCts?.Cancel(); // a running measurement refers to the previous file
            _dnsLoadCts = null;
            var dispatcher = Application.Current.Dispatcher;
            var result = await Task.Run(() => HostsApplier.Apply(Config, onLockWait: s =>
                dispatcher.BeginInvoke(() =>
                {
                    StatusText = Loc.T("Status.WaitingForLock", s);
                    Activity = Loc.T("Activity.WaitingForWindows", s);
                })));
            PendingChanges = false;
            SaveConfigNow();
            RefreshBackups();
            ReloadHostsPreview();
            var summary = Loc.T("Status.Written", result.Summary);
            if (result.Stats.ForeignLines > 0)
                summary += " " + Loc.T("Status.ForeignKept", result.Stats.ForeignLines);
            if (result.Stats.SourcesWithoutCache.Count > 0)
                summary += " " + Loc.T("Status.WithoutData", string.Join(", ", result.Stats.SourcesWithoutCache));
            StatusText = summary;

            // Measure in the background how long Windows needs to load the new file
            if (!AppPaths.IsCustomHostsPath)
            {
                measuring = true;
                _ = MeasureDnsLoadAsync(result.Stats, summary);
            }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Logger.Error("Writing the hosts file failed: " + ex);
            Dialogs.Error(Loc.T("Msg.WriteFailed", ex.Message));
            StatusText = Loc.T("Status.WriteFailed");
            return false;
        }
        finally
        {
            IsBusy = false;
            if (!measuring) Activity = "";
        }
    }

    // --- Load-time measurement ---
    private CancellationTokenSource? _dnsLoadCts;

    /// <summary>Shows live how long Windows loads the new hosts file, and warns if it takes long.</summary>
    private async Task MeasureDnsLoadAsync(MergeStats stats, string summary)
    {
        _dnsLoadCts?.Cancel();
        var cts = _dnsLoadCts = new CancellationTokenSource();
        try
        {
            var dispatcher = Application.Current.Dispatcher;
            // Last comparable measurement, otherwise the rule of thumb
            double est = stats.Paused ? 0
                : Settings.LastDnsLoadSeconds is double last && !Settings.LastDnsLoadTimedOut && Settings.LastDnsLoadNames > 0
                    ? last * stats.TotalNames / Settings.LastDnsLoadNames
                    : DnsLoadMonitor.Estimate(stats.TotalNames);
            string LoadingText(int s) => est >= 3 ? Loc.T("Activity.LoadingEst", s, Math.Ceiling(est)) : Loc.T("Activity.Loading", s);
            Activity = LoadingText(0);
            var secs = await DnsLoadMonitor.MeasureAsync(stats.ProbeHost, DnsLoadMonitor.MaxSeconds,
                s => dispatcher.BeginInvoke(() =>
                {
                    if (cts.IsCancellationRequested) return;
                    Activity = LoadingText(s);
                    if (s >= 2) StatusText = Loc.T("Status.DnsLoading", summary, s);
                }),
                cts.Token);
            if (cts.IsCancellationRequested) return;

            // Warn once per configuration, unless it got clearly slower or bigger
            var prevSecs = Settings.LastDnsLoadTime != null && !Settings.LastDnsLoadTimedOut ? Settings.LastDnsLoadSeconds : null;
            bool news = prevSecs is not double p || secs is not double now
                        || now > p * 1.25 + 2 || stats.TotalNames > Settings.LastDnsLoadNames * 1.1;

            // Without blocklists the measurement says nothing about the real load time
            if (!stats.Paused)
            {
                Settings.RecordDnsLoad(secs, stats.TotalNames, DnsLoadMonitor.MaxSeconds);
                SaveConfigNow();
            }
            StatusText = secs is double d
                ? Loc.T("Status.DnsLoaded", summary, d)
                : Loc.T("Status.DnsLoadTimeout", summary, DnsLoadMonitor.MaxSeconds);
            Logger.Info(secs is double v
                ? $"Windows DNS client loaded the hosts file in {v:0.0} s ({stats.TotalNames:N0} names, {stats.BlockAddresses:N0} blocking address(es))."
                : $"Windows DNS client did not finish loading the hosts file within {DnsLoadMonitor.MaxSeconds} s.");

            if (!WindowVisible)
            {
                // Running in the notification area: short note instead of a dialog
                Notify?.Invoke(secs is double sec ? Loc.T("Tray.Loaded", sec) : Loc.T("Tray.LoadTimeout", DnsLoadMonitor.MaxSeconds));
            }
            else if (!stats.Paused && news && secs is null or > DnsLoadMonitor.WarnSeconds)
            {
                var msg = Loc.T("Msg.SlowDnsLoad", secs ?? DnsLoadMonitor.MaxSeconds, stats.TotalNames);
                if (!(Settings.SpreadBlockIps && Settings.UseZeroIp)) msg += "\n\n" + Loc.T("Msg.SlowDnsLoadSpreadOff");
                Dialogs.Warn(msg);
            }
        }
        catch (OperationCanceledException) { /* a newer file was written */ }
        catch (Exception ex) { Logger.Warn("Load-time measurement failed: " + ex.Message); }
        finally
        {
            // a newer write has its own activity text – leave it alone
            if (_dnsLoadCts == cts) Activity = "";
        }
    }

    // --- Backups ---
    public void RefreshBackups()
    {
        var selected = SelectedBackup?.FullPath;
        Backups.Clear();
        foreach (var b in BackupService.List()) Backups.Add(b);
        SelectedBackup = Backups.FirstOrDefault(b => b.FullPath == selected);
    }

    private void CreateBackupNow()
    {
        var path = BackupService.CreateBackup(Settings.MaxBackups);
        RefreshBackups();
        StatusText = path == null ? Loc.T("Status.NoHostsFile") : Loc.T("Status.BackupCreated", Path.GetFileName(path));
    }

    private void RestoreBackup()
    {
        var b = SelectedBackup;
        if (b == null || !EnsureCanWrite()) return;
        if (!Dialogs.Confirm(Loc.T("Msg.RestoreBackup", b.FileName))) return;
        try
        {
            BackupService.Restore(b, Settings.MaxBackups, Settings.SetReadOnly);
            if (Settings.FlushDns) DnsCache.Flush();
            RefreshBackups();
            ReloadHostsPreview();
            StatusText = Loc.T("Status.BackupRestored", b.FileName);

            if (Dialogs.Confirm(Loc.T("Msg.RestoreImport")))
                ImportFromHosts(askIfEmpty: true);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Dialogs.Error(Loc.T("Msg.RestoreFailed", ex.Message));
        }
    }

    private void DeleteBackup()
    {
        var b = SelectedBackup;
        if (b == null || !Dialogs.Confirm(Loc.T("Msg.DeleteBackup", b.FileName), warning: true)) return;
        BackupService.Delete(b);
        RefreshBackups();
    }

    private void LoadBackupPreview()
    {
        if (SelectedBackup == null) { BackupPreview = ""; return; }
        try { BackupPreview = ReadPreview(File.ReadLines(SelectedBackup.FullPath), out _); }
        catch (Exception ex) { BackupPreview = Loc.T("Common.ReadError", ex.Message); }
    }

    // --- hosts preview ---
    public void ReloadHostsPreview()
    {
        try
        {
            if (!HostsFileService.Exists)
            {
                HostsPreview = "";
                HostsPreviewInfo = Loc.T("Hosts.NotExists");
                return;
            }
            var lines = HostsFileService.ReadLines();
            HostsPreview = ReadPreview(lines, out int total);
            var fi = new FileInfo(AppPaths.HostsPath);
            HostsPreviewInfo = Loc.T("Hosts.Info", total, fi.Length / 1024.0, fi.LastWriteTime) +
                               (HostsFileService.IsReadOnly ? Loc.T("Hosts.ReadOnlySuffix") : "");
        }
        catch (Exception ex)
        {
            HostsPreview = "";
            HostsPreviewInfo = Loc.T("Common.ReadError", ex.Message);
        }
    }

    private async Task ShowGeneratedPreviewAsync()
    {
        SaveConfigNow();
        IsBusy = true;
        StatusText = Loc.T("Status.CreatingPreview");
        try
        {
            var (content, stats) = await Task.Run(() => HostsMerger.Build(Config, HostsFileService.ReadLines()));
            HostsPreview = ReadPreview(content.Split("\r\n"), out int total);
            HostsPreviewInfo = Loc.T("Hosts.PreviewInfo", total, content.Length / 1024.0, stats.OwnActive,
                stats.RemoteHosts, stats.Duplicates, stats.Whitelisted);
            StatusText = Loc.T("Status.PreviewCreated");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string ReadPreview(IEnumerable<string> lines, out int total)
    {
        var sb = new StringBuilder();
        total = 0;
        foreach (var l in lines)
        {
            if (total < PreviewMaxLines) sb.AppendLine(l);
            total++;
        }
        if (total > PreviewMaxLines)
            sb.AppendLine("\n# … " + Loc.T("Hosts.PreviewTruncated", total - PreviewMaxLines) + " …");
        return sb.ToString();
    }

    private void RestoreDefaultHosts()
    {
        if (!EnsureCanWrite()) return;
        if (!Dialogs.Confirm(Loc.T("Msg.RestoreDefault"), warning: true)) return;
        HostsApplier.RestoreWindowsDefault(Settings);
        RefreshBackups();
        ReloadHostsPreview();
        PendingChanges = true;
        StatusText = Loc.T("Status.DefaultRestored");
    }

    // --- Task scheduler ---
    public void RefreshTaskStatus()
    {
        try
        {
            TaskExists = TaskSchedulerService.Exists();
            TaskStatus = TaskExists ? Loc.T("Task.Exists", TaskSchedulerService.TaskName) : Loc.T("Task.None");
            _trayAutostart = TaskSchedulerService.TrayExists();
            OnPropertyChanged(nameof(TrayAutostart));
        }
        catch (Exception ex)
        {
            TaskExists = false;
            TaskStatus = Loc.T("Task.Unknown", ex.Message);
        }
    }

    // --- Tray autostart ---
    private bool _trayAutostart;

    /// <summary>Start in the notification area at sign-in.</summary>
    public bool TrayAutostart
    {
        get => _trayAutostart;
        set
        {
            if (value == _trayAutostart) return;
            try
            {
                if (value)
                    TaskSchedulerService.CreateOrUpdateTray(InstallService.IsInstalled ? InstallService.InstalledExe : AppPaths.ExePath);
                else
                    TaskSchedulerService.DeleteTray();
                _trayAutostart = value;
            }
            catch (Exception ex)
            {
                Logger.Error("Tray autostart: " + ex.Message);
                Dialogs.Error(ex.Message);
            }
            OnPropertyChanged();
        }
    }

    private void CreateTask()
    {
        if (!IsAdmin)
        {
            EnsureCanWrite();
            return;
        }
        SaveConfigNow();

        var exe = AppPaths.ExePath;
        if (!InstallService.IsRunningInstalledCopy && AppPaths.IsSingleFile)
        {
            var r = Dialogs.YesNoCancel(Loc.T("Msg.TaskNotInstalled", exe, InstallService.InstallDir));
            if (r == MessageBoxResult.Cancel) return;
            if (r == MessageBoxResult.Yes)
            {
                exe = InstallService.Install(Settings);
                OnInstallStateChanged();
            }
        }

        TaskSchedulerService.CreateOrUpdate(Settings, exe);
        RefreshTaskStatus();

        var when = Loc.T(Settings.SyncOnStartup ? "Task.WhenStartup" : "Task.WhenHourly");
        var interval = SyncIntervalOptions.FirstOrDefault(o => o.Value == Settings.SyncIntervalHours)?.Name
                       ?? Settings.SyncIntervalHours + " h";
        Dialogs.Info(Loc.T("Msg.TaskCreated", when, interval));
    }

    private void RemoveTask()
    {
        if (!Dialogs.Confirm(Loc.T("Msg.RemoveTask"))) return;
        TaskSchedulerService.Delete();
        RefreshTaskStatus();
    }

    /// <summary>Runs the background sync now, due or not.</summary>
    private async Task RunSilentNowAsync()
    {
        SaveConfigNow();
        IsBusy = true;
        StatusText = Loc.T("Status.SyncRunning");
        try
        {
            var args = "--silent-update --force";
            if (AppPaths.IsCustomHostsPath) args += $" --hosts-file \"{AppPaths.HostsPath}\"";
            using var p = Process.Start(new ProcessStartInfo(AppPaths.ExePath, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppPaths.ExeDir
            });
            if (p != null) await p.WaitForExitAsync();
            ReloadExternalChanges();
            StatusText = Settings.LastSyncText;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // --- Program updates ---
    /// <summary>HostsPal is restarting itself: no prompts when closing.</summary>
    public bool IsRestarting { get; private set; }

    /// <summary>Silent update check at start, at most once a day.</summary>
    public async Task CheckForUpdatesOnStartAsync()
    {
        if (!Settings.CheckUpdatesOnStart || string.IsNullOrWhiteSpace(Settings.UpdateFeedUrl)) return;
        if (Settings.LastUpdateCheck is DateTime last && DateTime.Now - last < TimeSpan.FromHours(20)) return;
        await CheckForUpdatesAsync(interactive: false);
    }

    private async Task CheckForUpdatesAsync(bool interactive)
    {
        if (string.IsNullOrWhiteSpace(Settings.UpdateFeedUrl))
        {
            UpdateStatus = Loc.T("Updates.NoFeed");
            if (interactive) Dialogs.Info(Loc.T("Msg.UpdatesNoFeed"));
            return;
        }

        UpdateStatus = Loc.T("Updates.Checking");
        try
        {
            AvailableUpdate = await UpdateService.CheckAsync(Settings.UpdateFeedUrl);
            Settings.LastUpdateCheck = DateTime.Now;
            UpdateStatus = AvailableUpdate is { } u
                ? Loc.T("Updates.Available", u.VersionText)
                : Loc.T("Updates.UpToDate", DateTime.Now);
            if (interactive && AvailableUpdate == null) Dialogs.Info(Loc.T("Msg.UpToDate"));
        }
        catch (Exception ex)
        {
            UpdateStatus = Loc.T("Updates.CheckFailed", ex.Message);
            Logger.Warn("Update check failed: " + ex.Message);
            if (interactive) Dialogs.Error(UpdateStatus);
        }
    }

    private async Task InstallUpdateAsync()
    {
        var info = AvailableUpdate;
        if (info == null) return;
        var notes = string.IsNullOrWhiteSpace(info.Notes) ? "" : "\n\n" + Loc.T("Msg.UpdateNotes", info.Notes.Trim());
        if (notes.Length > 1500) notes = notes[..1500] + " …";
        if (!Dialogs.Confirm(Loc.T("Msg.InstallUpdate", info.VersionText, notes)))
            return;

        IsBusy = true;
        UpdateStatus = Loc.T("Updates.Downloading", info.VersionText);
        try
        {
            var file = await UpdateService.DownloadAsync(info);
            SaveConfigNow();
            UpdateService.Apply(file, info.Version);
            Restart();
        }
        catch (Exception ex)
        {
            UpdateStatus = Loc.T("Updates.Failed", ex.Message);
            Logger.Error("Update failed: " + ex.Message);
            Dialogs.Error(UpdateStatus);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Restarts HostsPal, already elevated.</summary>
    private void Restart()
    {
        SaveConfigNow();
        IsRestarting = true;
        var args = string.Join(' ', Environment.GetCommandLineArgs().Skip(1)
            .Where(a => !a.Equals("--tray", StringComparison.OrdinalIgnoreCase))
            .Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
        StartSuccessor(() => Process.Start(new ProcessStartInfo(AppPaths.ExePath, args)
        {
            UseShellExecute = true,
            WorkingDirectory = AppPaths.ExeDir
        }) != null);
        Application.Current.Shutdown();
    }

    /// <summary>Starts a process that takes over; gives up the single-instance role first.</summary>
    private static bool StartSuccessor(Func<bool> start)
    {
        SingleInstance.Release();
        try
        {
            if (start()) return true;
            SingleInstance.TryAcquire();
            return false;
        }
        catch
        {
            SingleInstance.TryAcquire();
            throw;
        }
    }

    // --- Export / import ---
    private void ExportConfig()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Export.Title"),
            FileName = Loc.T("Export.FileName", DateTime.Now.ToString("yyyy-MM-dd")),
            Filter = Loc.T("Export.Filter")
        };
        if (dlg.ShowDialog() != true) return;
        SaveConfigNow();
        ConfigService.ExportTo(Config, dlg.FileName);
        StatusText = Loc.T("Status.Exported", dlg.FileName);
    }

    private void ImportConfig()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Import.Title"),
            Filter = Loc.T("Import.Filter")
        };
        if (dlg.ShowDialog() != true) return;

        AppConfig imported;
        try { imported = ConfigService.ImportFrom(dlg.FileName); }
        catch (Exception ex)
        {
            Dialogs.Error(Loc.T("Msg.ImportReadError", ex.Message));
            return;
        }

        if (!Dialogs.Confirm(Loc.T("Msg.ImportConfirm", dlg.FileName, imported.Entries.Count,
                imported.Sources.Count, imported.Whitelist.Count), warning: true))
            return;

        Entries.Clear();
        foreach (var e in imported.Entries) Entries.Add(e);
        Sources.Clear();
        foreach (var s in imported.Sources) Sources.Add(s);
        Config.Groups = imported.Groups;
        WhitelistText = string.Join(Environment.NewLine, imported.Whitelist);

        var src = imported.Settings;
        Settings.BlockIp = src.BlockIp;
        Settings.SpreadBlockIps = src.SpreadBlockIps;
        Settings.FlushDns = src.FlushDns;
        Settings.CloseToTray = src.CloseToTray;
        Settings.CompactMode = src.CompactMode;
        Settings.MaxBackups = src.MaxBackups;
        Settings.SetReadOnly = src.SetReadOnly;
        Settings.HttpTimeoutSeconds = src.HttpTimeoutSeconds;
        Settings.SyncOnStartup = src.SyncOnStartup;
        Settings.SyncIntervalHours = src.SyncIntervalHours;
        Settings.NetworkWaitSeconds = src.NetworkWaitSeconds;
        Settings.UpdateFeedUrl = src.UpdateFeedUrl;
        Settings.CheckUpdatesOnStart = src.CheckUpdatesOnStart;
        Settings.AutoInstallUpdates = src.AutoInstallUpdates;

        SelectedGroup = GroupItems[0];
        RefreshGroups();
        RefreshView();
        MarkChanged();
        SaveConfigNow();
        StatusText = Loc.T("Status.ConfigImported");
    }

    // --- Installation ---
    private void OnInstallStateChanged()
    {
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(InstallStatus));
        CommandManager.InvalidateRequerySuggested();
    }

    private void Install()
    {
        SaveConfigNow();
        InstallService.Install(Settings);
        OnInstallStateChanged();
        RefreshTaskStatus();

        var msg = Loc.T("Msg.Installed", InstallService.InstallDir);
        if (AppPaths.IsPortable) msg += "\n\n" + Loc.T("Msg.InstalledPortable");
        if (Dialogs.Confirm(msg + "\n\n" + Loc.T("Msg.StartInstalled")))
        {
            IsRestarting = true;
            StartSuccessor(() => { InstallService.StartInstalled(); return true; });
            Application.Current.Shutdown();
        }
    }

    /// <summary>First start: offer installation and background sync in one step.</summary>
    public void OfferFirstRunSetup()
    {
        if (!IsAdmin || !AppPaths.IsSingleFile || AppPaths.IsPortable) return;

        // Installed with --quiet: only the background sync and the autostart are left to set up
        bool installed = InstallService.IsRunningInstalledCopy;
        if (installed && TaskSchedulerService.Exists()) return;

        var welcome = Loc.T("Msg.Welcome", InstallService.InstallDir);
        if (installed) // without the line about the installation
            welcome = string.Join('\n', welcome.Split('\n').Where(l => !l.Contains(InstallService.InstallDir)));
        if (!Dialogs.Confirm(welcome)) return;

        SaveConfigNow();
        var exe = InstallService.Install(Settings);
        TaskSchedulerService.CreateOrUpdate(Settings, exe);
        OnInstallStateChanged();
        RefreshTaskStatus();

        if (installed)
            Dialogs.Info(Loc.T("Msg.SetupDone"));
        else if (Dialogs.Confirm(Loc.T("Msg.SetupDone") + "\n\n" + Loc.T("Msg.StartInstalled")))
        {
            IsRestarting = true;
            StartSuccessor(() => { InstallService.StartInstalled(); return true; });
            Application.Current.Shutdown();
        }
    }

    private void Uninstall()
    {
        SaveConfigNow();
        if (InstallService.UninstallInteractive())
            Environment.Exit(0); // exit without saving – the data may be being deleted right now
        RefreshTaskStatus();
    }

    /// <summary>Takes over source status and timestamps written by the background sync.</summary>
    public void ReloadExternalChanges()
    {
        var t = ConfigService.LastWriteTime;
        if (t <= _lastOwnSave) return;
        _lastOwnSave = t;
        try
        {
            var fresh = ConfigService.Load(out _);
            foreach (var src in Sources)
            {
                var f = fresh.Sources.FirstOrDefault(x => x.Id == src.Id);
                if (f != null) ConfigService.CopySourceStatus(f, src);
            }
            if (fresh.Settings.BlockingEnabled && !Settings.BlockingEnabled)
            {
                bool loading = _loading;
                _loading = true; // already written by the background sync – nothing pending
                try
                {
                    Settings.BlockingEnabled = true;
                    Settings.BlockingPausedUntil = null;
                    Settings.BlockingPausedAt = null;
                }
                finally { _loading = loading; }
            }
            Settings.LastApplied = fresh.Settings.LastApplied;
            Settings.LastSyncRun = fresh.Settings.LastSyncRun;
            Settings.LastSyncSuccess = fresh.Settings.LastSyncSuccess;
            Settings.LastSyncResult = fresh.Settings.LastSyncResult;
            ConfigService.CopyDnsLoad(fresh.Settings, Settings);
            Settings.LastUpdateCheck = fresh.Settings.LastUpdateCheck;
            RefreshBackups();
            ReloadHostsPreview();
            OnPropertyChanged(nameof(SourceStats));
            OnPropertyChanged(nameof(BlockedNames));
        }
        catch (Exception ex)
        {
            Logger.Warn("config.json could not be reloaded: " + ex.Message);
        }
    }

    // --- Misc ---
    public void RestartAsAdmin()
    {
        SaveConfigNow();
        if (StartSuccessor(() => Admin.TryRestartElevated(Environment.GetCommandLineArgs().Skip(1).Where(a => a != "--no-elevate"))))
        {
            IsRestarting = true;
            Application.Current.Shutdown();
        }
        else
            StatusText = Loc.T("Status.AdminDenied");
    }

    private static void OpenFolder(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (File.Exists(path))
        {
            StartProcess("explorer.exe", $"/select,\"{path}\"");
            return;
        }
        Directory.CreateDirectory(path);
        StartProcess("explorer.exe", $"\"{path}\"");
    }

    private static void StartProcess(string file, string args)
    {
        try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }); }
        catch (Exception ex) { Dialogs.Error(ex.Message); }
    }
}
