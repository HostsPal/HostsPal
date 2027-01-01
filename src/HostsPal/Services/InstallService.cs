using System.Diagnostics;
using System.Windows;
using HostsPal.Infrastructure;
using HostsPal.Models;
using Microsoft.Win32;

namespace HostsPal.Services;

/// <summary>
/// Built-in installation: EXE in %ProgramFiles%\HostsPal, Start menu shortcut and an entry in
/// "Installed apps". The data stays in %ProgramData%\HostsPal.
/// </summary>
public static class InstallService
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\HostsPal";

    public static string InstallDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "HostsPal");

    public static string InstalledExe => Path.Combine(InstallDir, "HostsPal.exe");

    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "HostsPal.lnk");

    public static bool IsInstalled => File.Exists(InstalledExe);

    public static bool IsRunningInstalledCopy =>
        string.Equals(Path.GetFullPath(AppPaths.ExePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    /// <summary>Installs or updates HostsPal; returns the path of the installed EXE.</summary>
    /// <param name="trayAutostart">False: only an existing tray autostart is updated.</param>
    public static string Install(AppSettings settings, bool trayAutostart = true)
    {
        if (!AppPaths.IsSingleFile)
            throw new InvalidOperationException(Loc.T("Install.ErrNotSingleFile"));

        Directory.CreateDirectory(InstallDir);
        if (!IsRunningInstalledCopy)
        {
            // A running copy keeps the EXE locked
            SingleInstance.RequestExit(TimeSpan.FromSeconds(10));
            try
            {
                File.Copy(AppPaths.ExePath, InstalledExe, overwrite: true);
            }
            catch (IOException)
            {
                // Still in use: a running EXE can be renamed, the next start cleans up
                try
                {
                    var old = InstalledExe + ".old";
                    try { if (File.Exists(old)) File.Delete(old); }
                    catch { old = InstalledExe + $".{DateTime.Now:yyyyMMddHHmmss}.old"; }
                    File.Move(InstalledExe, old);
                    File.Copy(AppPaths.ExePath, InstalledExe, overwrite: true);
                }
                catch (IOException)
                {
                    throw new InvalidOperationException(Loc.T("Install.ErrInUse"));
                }
            }
        }

        MigratePortableData();
        CreateShortcut();
        RegisterUninstall();
        RemoveLegacyHorst(settings);

        // Point an existing task to the new location
        if (TaskSchedulerService.Exists())
            TaskSchedulerService.CreateOrUpdate(settings, InstalledExe);

        // Notification area icon at sign-in (protection on/off switch)
        try
        {
            if (trayAutostart) TaskSchedulerService.CreateOrUpdateTray(InstalledExe);
            else TaskSchedulerService.UpdateTrayPath(InstalledExe);
        }
        catch (Exception ex) { Logger.Warn("Tray autostart could not be set up: " + ex.Message); }

        Logger.Info($"Installed to {InstallDir}");
        return InstalledExe;
    }

    /// <summary>
    /// Installs or updates without dialogs. The hosts file, the background sync and the autostart are left
    /// to the setup at the first start, where the user agrees to them.
    /// </summary>
    public static void InstallQuiet()
    {
        bool wasRunning = SingleInstance.IsRunning();
        Install(ConfigService.Load(out _).Settings, trayAutostart: false);
        if (wasRunning) TaskSchedulerService.StartTray();
    }

    /// <summary>Moves the data of a portable copy to %ProgramData%\HostsPal.</summary>
    private static void MigratePortableData()
    {
        var target = AppPaths.ProgramDataDir;
        if (File.Exists(Path.Combine(target, "config.json"))) return;

        // Portable copy, or the data folder of the former name "Horst"
        var legacyData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Horst");
        string? sourceDir = AppPaths.IsPortable && File.Exists(AppPaths.ConfigFile) ? AppPaths.ExeDir
            : File.Exists(Path.Combine(legacyData, "config.json")) ? legacyData
            : null;
        if (sourceDir == null) return;

        Directory.CreateDirectory(target);
        File.Copy(Path.Combine(sourceDir, "config.json"), Path.Combine(target, "config.json"));
        foreach (var sub in new[] { "backups", "cache" })
        {
            var src = Path.Combine(sourceDir, sub);
            if (!Directory.Exists(src)) continue;
            var dst = Path.Combine(target, sub);
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), overwrite: true);
        }
        Logger.Info($"Data migrated from {sourceDir} to {target}");
    }

    private static void CreateShortcut()
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
                        ?? throw new InvalidOperationException("WScript.Shell is not available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(ShortcutPath);
            link.TargetPath = InstalledExe;
            link.WorkingDirectory = InstallDir;
            link.IconLocation = InstalledExe + ",0";
            link.Description = "HostsPal – Hosts-Manager";
            link.Save();
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }

    /// <summary>Updates version and size in "Installed apps".</summary>
    public static void UpdateRegistration(string version)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(UninstallKey, writable: true);
            if (key == null) return;
            key.SetValue("DisplayVersion", version);
            key.SetValue("QuietUninstallString", QuietUninstallCommand);
            key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
        }
        catch (Exception ex)
        {
            Logger.Warn("Could not update the registration: " + ex.Message);
        }
    }

    /// <summary>Removes what the former name "Horst" left behind.</summary>
    private static void RemoveLegacyHorst(AppSettings settings)
    {
        const string legacy = "Horst";
        try
        {
            TaskSchedulerService.DeleteIfExists(legacy + " Silent Update");
            var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), legacy + ".lnk");
            if (File.Exists(lnk)) File.Delete(lnk);
            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + legacy, false);
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), legacy);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex)
        {
            Logger.Warn("Could not fully remove leftovers of the previous version: " + ex.Message);
        }
    }

    private static string QuietUninstallCommand => $"\"{InstalledExe}\" --uninstall --quiet";

    private static void RegisterUninstall()
    {
        using var key = Registry.LocalMachine.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "HostsPal – Hosts-Manager");
        key.SetValue("DisplayVersion", AppState.Version);
        key.SetValue("Publisher", "HostsPal");
        key.SetValue("DisplayIcon", InstalledExe + ",0");
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
        key.SetValue("QuietUninstallString", QuietUninstallCommand);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
    }

    /// <summary>Interactive uninstallation; true if HostsPal was removed.</summary>
    public static bool UninstallInteractive()
    {
        if (!Dialogs.Confirm(Loc.T("Uninstall.Confirm")))
            return false;

        // A running instance keeps the EXE locked
        if (!SingleInstance.RequestExit(TimeSpan.FromSeconds(10)))
            Logger.Warn("Uninstall: the running HostsPal instance did not exit.");

        var cfg = ConfigService.Load(out _);

        var hosts = Dialogs.Show(Loc.T("Uninstall.ResetHosts"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);

        bool deleteData = Dialogs.Confirm(Loc.T("Uninstall.DeleteData", AppPaths.ProgramDataDir), warning: true);

        try
        {
            RemoveTasks();
            if (hosts == MessageBoxResult.Yes) HostsApplier.RestoreWindowsDefault(cfg.Settings);
        }
        catch (Exception ex)
        {
            Logger.Error("Uninstall: " + ex);
            Dialogs.Error(Loc.T("Uninstall.Error", ex.Message));
        }

        RemoveRegistration();

        Dialogs.Info(Loc.T("Uninstall.Done"));

        DeleteAfterExit(deleteData);
        return true;
    }

    /// <summary>
    /// Uninstalls without dialogs: takes the blocklists out of the hosts file and keeps own entries,
    /// sections of other programs and the data folder.
    /// </summary>
    public static void UninstallQuiet()
    {
        if (!SingleInstance.RequestExit(TimeSpan.FromSeconds(10)))
            Logger.Warn("Uninstall: the running HostsPal instance did not exit.");

        RemoveTasks();
        if (HostsFileService.ReadText().Contains(HostsMerger.GeneratedBy, StringComparison.Ordinal))
        {
            var cfg = ConfigService.Load(out _);
            cfg.Settings.BlockingEnabled = false; // not saved, a reinstall starts with protection on
            HostsApplier.Apply(cfg, skipIfUnchanged: true);
        }
        RemoveRegistration();
        DeleteAfterExit(deleteData: false);
    }

    private static void RemoveTasks()
    {
        if (TaskSchedulerService.Exists()) TaskSchedulerService.Delete();
        foreach (var task in TaskSchedulerService.AllTrayTasks())
            TaskSchedulerService.DeleteIfExists(task);
    }

    private static void RemoveRegistration()
    {
        try { File.Delete(ShortcutPath); } catch { /* ignorieren */ }
        try { Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); } catch { /* ignorieren */ }
        Logger.Info("HostsPal uninstalled");
    }

    /// <summary>A running EXE cannot delete itself: a hidden cmd.exe does it after exit.</summary>
    private static void DeleteAfterExit(bool deleteData)
    {
        var targets = new List<string> { InstallDir };
        if (deleteData) targets.Add(AppPaths.ProgramDataDir);
        var rm = string.Join(" & ", targets.Select(t => $"rmdir /s /q \"{t}\""));
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 4 >nul & {rm}")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetTempPath()
        });
    }

    /// <summary>Starts the installed copy, already elevated.</summary>
    public static void StartInstalled() =>
        Process.Start(new ProcessStartInfo(InstalledExe) { UseShellExecute = true, WorkingDirectory = InstallDir });
}
