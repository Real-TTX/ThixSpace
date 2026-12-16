namespace ThixSpace.Core.Models;

public enum ThemeChoice
{
    System = 0,
    Light = 1,
    Dark = 2,
}

/// <summary>How often ThixSpace analyses the sources of this computer again by itself.</summary>
public enum AutoScanInterval
{
    Never = 0,
    Daily = 1,
    Weekly = 2,
    Monthly = 3,
}

/// <summary>What the colours of the map say.</summary>
public enum MapColoring
{
    /// <summary>The kind of each file (Videos, Bilder ...).</summary>
    ByType = 0,

    /// <summary>What grew (red) and what shrank (blue) since the analysis it is compared with.</summary>
    ByChange = 1,
}

/// <summary>The settings of this computer (settings.json). Only <see cref="Business.SettingsService"/> writes them.</summary>
public sealed record AppSettings
{
    /// <summary>The choices of <see cref="KeepAnalyses"/> (0 = all).</summary>
    public static readonly IReadOnlyList<int> KeepAnalysesChoices = [5, 10, 20, 50, 0];

    public ThemeChoice Theme { get; init; } = ThemeChoice.System;

    /// <summary>The language of the program: null = like the system, "de" or "en" (MatDesktop's MatLanguage); takes effect at the next start.</summary>
    public string? Language { get; init; }

    /// <summary>
    /// "Anwendung ins Tray minimieren" (installer.json, Einstellungen › Allgemein): on, the icon in the tray (macOS: the menu bar, in the Dock
    /// only while the window is open) and closing the window only hides it; off, no tray icon, closing the window ends ThixSpace and a start
    /// in the background shows the window. Off by default: ThixSpace is a program you open to look at a disk and close again.
    /// </summary>
    public bool MinimizeToTray { get; init; }

    /// <summary>How many analyses are kept per source (0 = all); the oldest go first.</summary>
    public int KeepAnalyses { get; init; } = 20;

    /// <summary>Analyse the sources of this computer again by themselves (in the background, the tray says what changed).</summary>
    public AutoScanInterval AutoScan { get; init; } = AutoScanInterval.Never;

    /// <summary>Tell in a notification what changed after an analysis that ran by itself.</summary>
    public bool NotifyChanges { get; init; } = true;

    /// <summary>Deleting asks first (a file to the trash, a folder of a share for good).</summary>
    public bool ConfirmDelete { get; init; } = true;

    public MapColoring MapColoring { get; init; } = MapColoring.ByType;

    public bool CheckForUpdates { get; init; } = true;

    /// <summary>Full auto update: install new versions without asking (on by default, the setup offers it).</summary>
    public bool InstallUpdatesAutomatically { get; init; } = true;

    /// <summary>The normal size of the main window (device-independent pixels; also while it is maximised: the size it goes back to).</summary>
    public double WindowWidth { get; init; } = 1280;

    public double WindowHeight { get; init; } = 820;

    /// <summary>
    /// Where the main window was: its top left corner in the units of the desktop (MatDesktop's MatWindowPlacement), null when it was never
    /// placed (it starts centred). At the start MatDesktop checks it against the screens connected now.
    /// </summary>
    public int? WindowX { get; init; }

    public int? WindowY { get; init; }

    /// <summary>How the main window was shown: Normal, Maximized or FullScreen (MatWindowMode; it starts so again).</summary>
    public string WindowMode { get; init; } = "Normal";

    /// <summary>The width of the list beside the map.</summary>
    public double TreeWidth { get; init; } = 470;

    /// <summary>The menu at the left of the main window is folded to its icons.</summary>
    public bool IsSidebarCollapsed { get; init; }

    /// <summary>The source the map showed last.</summary>
    public Guid? LastSourceId { get; init; }

    /// <summary>The drives of this computer were offered as sources once (first start).</summary>
    public bool DrivesOffered { get; init; }

    public CloudSettings Cloud { get; init; } = new();
}

/// <summary>The connection to MatCloud. The device token is stored protected (DPAPI / Keychain), not in here.</summary>
public sealed record CloudSettings
{
    /// <summary>The address of the cloud, e.g. https://cloud.example.com. Empty = not connected.</summary>
    public string ServerUrl { get; init; } = "";

    public string UserName { get; init; } = "";

    public string DisplayName { get; init; } = "";

    public string DeviceName { get; init; } = "";

    public long DeviceId { get; init; }

    /// <summary>The highest revision of the account this computer has applied.</summary>
    public long LastRevision { get; init; }

    /// <summary>The device token, protected for this user (Windows DPAPI); on macOS it lives in the Keychain.</summary>
    public string ProtectedToken { get; init; } = "";

    public bool IsConnected => ServerUrl.Length > 0 && DeviceId > 0;
}
