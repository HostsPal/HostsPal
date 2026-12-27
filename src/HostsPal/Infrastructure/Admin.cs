using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace HostsPal.Infrastructure;

public static class Admin
{
    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Restarts HostsPal with a UAC prompt; false if the user declined.</summary>
    public static bool TryRestartElevated(IEnumerable<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo(AppPaths.ExePath)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppPaths.ExeDir,
                Arguments = string.Join(' ', args.Select(Quote))
            };
            Process.Start(psi);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED
        {
            return false;
        }
    }

    private static string Quote(string arg) =>
        arg.Length == 0 || arg.Any(char.IsWhiteSpace) || arg.Contains('"')
            ? "\"" + arg.Replace("\"", "\\\"") + "\""
            : arg;
}
