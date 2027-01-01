using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Text;
using HostsPal.Infrastructure;
using HostsPal.Models;

namespace HostsPal.Services;

/// <summary>
/// Creates and removes the scheduled task for --silent-update (schtasks.exe, XML).
/// It runs hidden as SYSTEM, also when nobody is signed in.
/// </summary>
public static class TaskSchedulerService
{
    public const string TaskName = "HostsPal Silent Update";

    /// <summary>Delay after a trigger, until network and DNS client are up.</summary>
    private const string TriggerDelay = "PT30S";

    public static bool Exists() => RunSchtasks($"/Query /TN \"{TaskName}\"", out _) == 0;

    public static void CreateOrUpdate(AppSettings settings, string? exePath = null)
    {
        var xml = BuildXml(settings, exePath ?? AppPaths.ExePath);
        var tmp = Path.Combine(Path.GetTempPath(), $"hostspal-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tmp, xml, Encoding.Unicode); // schtasks erwartet UTF-16
            if (RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tmp}\" /F", out var output) != 0)
                throw new InvalidOperationException(Loc.T("Task.ErrCreate", output.Trim()));
            Logger.Info($"Scheduled task created (after start: {settings.SyncOnStartup}, " +
                        $"interval: {settings.SyncIntervalHours} h, hourly due check)");
        }
        finally
        {
            try { File.Delete(tmp); } catch { /* ignorieren */ }
        }
    }

    public static void DeleteIfExists(string name)
    {
        if (RunSchtasks($"/Query /TN \"{name}\"", out _) == 0)
            RunSchtasks($"/Delete /TN \"{name}\" /F", out _);
    }

    public static void Delete()
    {
        if (RunSchtasks($"/Delete /TN \"{TaskName}\" /F", out var output) != 0)
            throw new InvalidOperationException(Loc.T("Task.ErrDelete", output.Trim()));
        Logger.Info("Scheduled task removed");
    }

    internal static string BuildXml(AppSettings s, string exePath)
    {
        // HostsPal exits at once if no sync is due, so frequent triggers cost nothing
        var triggers = new StringBuilder();

        if (s.SyncOnStartup)
        {
            // Boot
            triggers.Append($"<BootTrigger><Enabled>true</Enabled><Delay>{TriggerDelay}</Delay></BootTrigger>");

            // Sign-in: with Fast Startup, switching on fires no boot trigger
            triggers.Append($"<LogonTrigger><Enabled>true</Enabled><Delay>{TriggerDelay}</Delay></LogonTrigger>");

            // Wake-up from sleep, hibernation or Modern Standby
            triggers.Append(EventTrigger("System",
                "*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1]]",
                "*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=507]]"));

            // Network connected, for starts without a connection
            triggers.Append(EventTrigger("Microsoft-Windows-NetworkProfile/Operational",
                "*[System[Provider[@Name='Microsoft-Windows-NetworkProfile'] and EventID=10000]]"));
        }

        // Hourly, for PCs that keep running and as a retry
        var start = DateTime.Today.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        triggers.Append("<TimeTrigger><Repetition><Interval>PT1H</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>" +
                        $"<StartBoundary>{start}</StartBoundary><Enabled>true</Enabled></TimeTrigger>");

        var exe = SecurityElement.Escape(exePath);
        var workDir = SecurityElement.Escape(Path.GetDirectoryName(exePath) ?? AppPaths.ExeDir);

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>HostsPal</Author>
                <Description>Synchronizes the HostsPal blocklists after start and every few hours and rewrites the hosts file when needed. https://www.hostspal.net</Description>
              </RegistrationInfo>
              <Triggers>{triggers}</Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>S-1-5-18</UserId>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>true</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT30M</ExecutionTimeLimit>
                <Priority>6</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>"{exe}"</Command>
                  <Arguments>--silent-update</Arguments>
                  <WorkingDirectory>{workDir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    // --- Tray autostart (per user) ---
    public const string TrayTaskPrefix = "HostsPal Tray";

    /// <summary>Every Windows user has an own task.</summary>
    public static string TrayTaskName => $"{TrayTaskPrefix} ({Environment.UserName})";

    public static bool TrayExists() => RunSchtasks($"/Query /TN \"{TrayTaskName}\"", out _) == 0;

    /// <summary>Starts HostsPal with --tray at sign-in, elevated without a UAC prompt.</summary>
    public static void CreateOrUpdateTray(string exePath)
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new InvalidOperationException("Unknown user.");
        var exe = SecurityElement.Escape(exePath);
        var workDir = SecurityElement.Escape(Path.GetDirectoryName(exePath) ?? AppPaths.ExeDir);
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>HostsPal</Author>
                <Description>Starts HostsPal in the notification area at sign-in (protection on/off switch). https://www.hostspal.net</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger><Enabled>true</Enabled><UserId>{sid}</UserId><Delay>PT3S</Delay></LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{sid}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>"{exe}"</Command>
                  <Arguments>--tray</Arguments>
                  <WorkingDirectory>{workDir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
        var tmp = Path.Combine(Path.GetTempPath(), $"hostspal-tray-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            if (RunSchtasks($"/Create /TN \"{TrayTaskName}\" /XML \"{tmp}\" /F", out var output) != 0)
                throw new InvalidOperationException(Loc.T("Task.ErrCreate", output.Trim()));
            Logger.Info($"Tray autostart task created for {Environment.UserName}: {exePath}");
        }
        finally
        {
            try { File.Delete(tmp); } catch { /* ignore */ }
        }
    }

    /// <summary>Starts the tray instance in the session of the user, if the autostart is set up.</summary>
    public static void StartTray()
    {
        if (TrayExists()) RunSchtasks($"/Run /TN \"{TrayTaskName}\"", out _);
    }

    public static void DeleteTray()
    {
        if (RunSchtasks($"/Delete /TN \"{TrayTaskName}\" /F", out var output) != 0)
            throw new InvalidOperationException(Loc.T("Task.ErrDelete", output.Trim()));
        Logger.Info("Tray autostart task removed");
    }

    /// <summary>Names of the tray autostart tasks of all users.</summary>
    public static List<string> AllTrayTasks()
    {
        var names = new List<string>();
        if (RunSchtasks("/Query /FO CSV /NH", out var output) != 0) return names;
        foreach (var line in output.Split('\n'))
        {
            var name = line.Split(',')[0].Trim().Trim('"').TrimStart('\\');
            if (name.StartsWith(TrayTaskPrefix + " (", StringComparison.OrdinalIgnoreCase) && !names.Contains(name))
                names.Add(name);
        }
        return names;
    }

    /// <summary>Points existing tray tasks to a new EXE location.</summary>
    public static void UpdateTrayPath(string exePath)
    {
        if (TrayExists()) CreateOrUpdateTray(exePath);
    }

    private static string EventTrigger(string channel, params string[] xpaths)
    {
        var selects = string.Concat(xpaths.Select(x => $"<Select Path=\"{channel}\">{x}</Select>"));
        var query = $"<QueryList><Query Id=\"0\" Path=\"{channel}\">{selects}</Query></QueryList>";
        return $"<EventTrigger><Enabled>true</Enabled><Subscription>{SecurityElement.Escape(query)}</Subscription>" +
               $"<Delay>{TriggerDelay}</Delay></EventTrigger>";
    }

    private static int RunSchtasks(string args, out string output)
    {
        var psi = new ProcessStartInfo("schtasks.exe", args)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = OemEncoding(),
            StandardErrorEncoding = OemEncoding()
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("schtasks.exe could not be started.");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit(30000);
        output = stdout.Result + stderr.Result;
        return p.ExitCode;
    }

    private static Encoding OemEncoding()
    {
        try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
        catch { return Encoding.UTF8; }
    }
}
