using System.Runtime.InteropServices;

namespace HostsPal.Infrastructure;

/// <summary>
/// One HostsPal instance per Windows session; a second start brings the first one to the front.
/// Its messages are allowed through UIPI because the running instance is usually elevated.
/// </summary>
public static partial class SingleInstance
{
    /// <summary>Portable copies and test runs with --hosts-file count as separate instances.</summary>
    private static readonly string Scope = AppPaths.IsPortable || AppPaths.IsCustomHostsPath
        ? "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes((AppPaths.DataDir + "|" + AppPaths.HostsPath).ToLowerInvariant())))[..12]
        : "";

    private static readonly string MutexName = @"Local\HostsPal.Instance" + Scope;
    private static Mutex? _mutex;

    /// <summary>Asks the running instance to show its window.</summary>
    public static readonly uint ShowMessage = RegisterWindowMessage("HostsPal.ShowWindow.1" + Scope);

    /// <summary>Asks the running instance to exit (uninstallation).</summary>
    public static readonly uint ExitMessage = RegisterWindowMessage("HostsPal.Exit.1" + Scope);

    /// <summary>Sent by Explorer after a restart: the tray icon has to be added again.</summary>
    private static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    /// <summary>True if another instance is running, elevated or not.</summary>
    public static bool IsRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(MutexName, out var m)) return false;
            m.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true; // exists, but belongs to an elevated instance
        }
    }

    /// <summary>Becomes the running instance; false if another one was faster.</summary>
    public static bool TryAcquire()
    {
        try
        {
            var m = new Mutex(true, MutexName, out bool createdNew);
            if (!createdNew)
            {
                m.Dispose();
                return false;
            }
            _mutex = m;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        // let messages from non-elevated processes through
        foreach (var msg in new[] { ShowMessage, ExitMessage, TaskbarCreated })
            ChangeWindowMessageFilter(msg, MsgfltAdd);
        return true;
    }

    /// <summary>Gives up the instance role, e.g. before a restart.</summary>
    public static void Release()
    {
        if (_mutex == null) return;
        try { _mutex.ReleaseMutex(); } catch (ApplicationException) { /* not owned by this thread */ }
        _mutex.Dispose();
        _mutex = null;
    }

    /// <summary>Sends a message to all top-level windows.</summary>
    public static void Broadcast(uint message)
    {
        // pass on the right to bring a window to the front
        AllowSetForegroundWindow(AsfwAny);
        PostMessage(HwndBroadcast, message, 0, 0);
    }

    /// <summary>Asks a running instance to exit and waits for it.</summary>
    public static bool RequestExit(TimeSpan timeout)
    {
        if (_mutex != null || !IsRunning()) return true; // this process is the instance itself
        Broadcast(ExitMessage);
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            Thread.Sleep(200);
            if (!IsRunning()) return true;
        }
        return false;
    }

    private const uint MsgfltAdd = 1;
    private const int AsfwAny = -1;
    private static readonly nint HwndBroadcast = 0xFFFF;

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChangeWindowMessageFilter(uint message, uint flag);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);
}
