namespace ThixSpace.Core.Infrastructure;

/// <summary>
/// Where ThixSpace keeps its files. Program files and user data are separate: updates and uninstalling never touch the
/// user data unless the user decides so. Sources and analyses live in space.db; the trees of the analyses can be large,
/// so the cloud gets a smaller copy of each (see Business.SyncService).
///   Windows: %LocalAppData%\ThixSpace (history, settings, updates, logs)
///   macOS:   ~/Library/Application Support/ThixSpace
/// </summary>
public static class AppPaths
{
    /// <summary>Developers can point ThixSpace to a separate folder (sample data, screenshots) with this variable.</summary>
    public const string DataDirectoryVariable = "THIXSPACE_DATA_DIR";

    private static string? _dataDirectoryOverride = NullIfEmpty(Environment.GetEnvironmentVariable(DataDirectoryVariable));

    public static string DataDirectory => _dataDirectoryOverride ?? Path.Combine(UserFolder(), AppInfo.ProductName);

    /// <summary>Sources and analyses (SQLite).</summary>
    public static string DatabaseFile => Path.Combine(DataDirectory, "space.db");

    public static string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public static string UpdateDirectory => Path.Combine(DataDirectory, "updates");

    public static string LogDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>Where SMB shares are mounted on macOS when ThixSpace mounts them itself.</summary>
    public static string MountDirectory => Path.Combine(DataDirectory, "mounts");

    /// <summary>True when a developer or a test pointed ThixSpace to its own folder: it is then its own instance.</summary>
    public static bool HasOverride => _dataDirectoryOverride is not null;

    /// <summary>Tests use a temporary folder.</summary>
    internal static void UseDirectoryForTests(string? directory) => _dataDirectoryOverride = directory;

    private static string UserFolder() => OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
        : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
