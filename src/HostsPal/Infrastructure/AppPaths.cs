namespace HostsPal.Infrastructure;

/// <summary>
/// Data lives in %ProgramData%\HostsPal, shared by the UI and the scheduled task (SYSTEM).
/// With a config.json or portable.txt next to the EXE, HostsPal runs portable.
/// </summary>
public static class AppPaths
{
    public static string ExeDir { get; } = AppContext.BaseDirectory;

    public static bool IsPortable { get; } =
        File.Exists(Path.Combine(ExeDir, "config.json")) || File.Exists(Path.Combine(ExeDir, "portable.txt"));

    public static string ProgramDataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HostsPal");

    public static string DataDir => IsPortable ? ExeDir : ProgramDataDir;

    public static string ConfigFile => Path.Combine(DataDir, "config.json");
    public static string BackupDir => Path.Combine(DataDir, "backups");
    public static string CacheDir => Path.Combine(DataDir, "cache");
    public static string LogDir => Path.Combine(DataDir, "logs");

    public static string DefaultHostsPath { get; } =
        Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");

    /// <summary>The hosts file; --hosts-file overrides it for tests.</summary>
    public static string HostsPath { get; set; } = DefaultHostsPath;

    public static bool IsCustomHostsPath =>
        !string.Equals(Path.GetFullPath(HostsPath), Path.GetFullPath(DefaultHostsPath), StringComparison.OrdinalIgnoreCase);

    public static string ExePath => Environment.ProcessPath ?? Path.Combine(ExeDir, "HostsPal.exe");

    /// <summary>True for the single-file EXE, which is required for the installation.</summary>
    public static bool IsSingleFile => !File.Exists(Path.Combine(ExeDir, "HostsPal.dll"));
}
