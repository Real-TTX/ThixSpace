using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MatDesktop;
using ThixSpace.Core.Business;
using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;
using ThixSpace.Core.Platform;
using ThixSpace.Pages;

namespace ThixSpace;

/// <summary>
/// The main window: the map, the sources, the analyses, the settings and About in one window (DESK-03/04). Closing it only hides it when
/// "Anwendung ins Tray minimieren" is on: ThixSpace keeps running in the tray / menu bar (automatic analyses); off, closing it ends ThixSpace
/// (TrayBehavior). Keys: Ctrl/Cmd+1/2/3 the sections, +, settings, +B fold the menu, +N a new source, F5 analyse again, Esc back to the map.
/// </summary>
public partial class MainWindow : MatWindow
{
    private readonly MapPage _map = new();
    private readonly Lazy<SourcesPage> _sources = new(() => new SourcesPage());
    private readonly Lazy<AnalysesPage> _analyses = new(() => new AnalysesPage());
    private readonly Lazy<SettingsPage> _settings = new(() => new SettingsPage());
    private readonly Lazy<AboutPage> _about = new(() => new AboutPage());
    private readonly DispatcherTimer _scanTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly MatNavItem _navMap;
    private readonly MatNavItem _navSources;
    private readonly MatNavItem _navAnalyses;
    private readonly MatNavItem _navSettings;

    public MainWindow()
    {
        InitializeComponent();
        UseOwnTitleBar();
        var settings = SettingsService.Get();
        // where it was; outside the screens connected now centred in its default size, maximised again on its screen (MatDesktop)
        var defaults = new AppSettings();
        RestorePlacement(
            new MatWindowPlacement(settings.WindowX, settings.WindowY, settings.WindowWidth, settings.WindowHeight, MatWindowPlacement.ParseMode(settings.WindowMode)),
            new Size(defaults.WindowWidth, defaults.WindowHeight));

        TitleBar.Logo = Ui.Logo;
        TitleBar.CloseRequested += (_, e) =>
        {
            e.Handled = true;
            CloseToTrayOrExit();
        };

        var command = Ui.CommandKey.Name;
        _navMap = new MatNavItem("grid", T("Karte", "Map"), $"{command}+1") { IsCurrent = true };
        _navSources = new MatNavItem("hard-drive", T("Quellen", "Sources"), $"{command}+2");
        _navAnalyses = new MatNavItem("bar-chart", T("Analysen", "Analyses"), $"{command}+3");
        _navSettings = new MatNavItem("settings", T("Einstellungen", "Settings"), $"{command}+,");
        Sidebar.Items.AddRange([_navMap, _navSources, _navAnalyses]);
        Sidebar.Settings = _navSettings;
        Sidebar.Version = AppInfo.Version;
        Sidebar.Channel = AppInfo.Channel;
        Sidebar.TitleBar = TitleBar;
        Sidebar.IsFolded = settings.IsSidebarCollapsed;
        Sidebar.FoldShortcut = $"{command}+B";
        Sidebar.ItemInvoked += (_, item) => OnNavInvoked(item);
        Sidebar.AboutRequested += (_, _) => ShowAbout();
        Sidebar.UpdateRequested += (_, _) => ShowAbout();
        Sidebar.FoldChanged += (_, folded) =>
        {
            SettingsService.Remember(current => current with { IsSidebarCollapsed = folded });
            ApplySidebar();
        };
        AddToMenuFoot();
        PageHost.Content = _map;

        PlacementChanged += (_, placement) => SettingsService.Remember(current => current with
        {
            WindowX = placement.X,
            WindowY = placement.Y,
            WindowWidth = placement.Width,
            WindowHeight = placement.Height,
            WindowMode = placement.Mode.ToString(),
        });

        _scanTimer.Tick += (_, _) => RefreshScanStatus();
        ScanService.Started += (_, _) => Ui.Post(() =>
        {
            RefreshScanStatus();
            _scanTimer.Start();
        });
        ScanService.Finished += (_, _) => Ui.Post(() =>
        {
            _scanTimer.Stop();
            RefreshScanStatus();
        });

        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        UpdateCoordinator.Checked += (_, _) => Ui.Post(ApplySidebar);
        SyncService.StatusChanged += (_, _) => Ui.Post(RefreshCloudStatus);
        SettingsService.Changed += (_, _) => Ui.Post(RefreshCloudStatus);
        ApplySidebar();
    }

    /// <summary>Set by App when the application ends: then the window really closes.</summary>
    public bool IsExiting { get; set; }

    public bool IsSidebarCollapsed => Sidebar.IsFolded;

    public Button SidebarToggle => Sidebar.FoldButton;

    /// <summary>The version at the foot of the menu (<c>Version 1.0.0 · release</c>, SETUP-07): it opens About.</summary>
    public Button VersionButton => Sidebar.VersionButton;

    public TextBlock CloudText { get; private set; } = null!;

    public MapPage MapPage => _map;

    public SourcesPage SourcesPage => _sources.Value;

    public AnalysesPage AnalysesPage => _analyses.Value;

    public SettingsPage SettingsPage => _settings.Value;

    public object? CurrentPage => PageHost.Content;

    private Button CloudStatus { get; set; } = null!;

    private Ellipse CloudDot { get; set; } = null!;

    public void ToggleSidebar() => Sidebar.IsFolded = !Sidebar.IsFolded;

    /// <summary>Tray, second start, Dock: show the window in front.</summary>
    public void ShowFromTray()
    {
        TrayBehavior.ApplyDock(windowShown: true);
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        WindowActivation.BringToFront(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
    }

    /// <summary>The map; of a source, an analysis and a comparison when given.</summary>
    public void ShowMap(Guid? sourceId = null, Guid? analysisId = null, Guid? compareWith = null)
    {
        Sidebar.Select(_navMap);
        PageHost.Content = _map;
        if (sourceId is { } id)
        {
            _map.ShowSource(id, analysisId, compareWith);
        }
    }

    public void ShowSources(bool createNew = false)
    {
        Sidebar.Select(_navSources);
        PageHost.Content = _sources.Value;
        if (createNew)
        {
            _sources.Value.ShowNew();
        }
        else
        {
            _sources.Value.ShowList();
        }
    }

    public void ShowAnalyses(Guid? sourceId = null)
    {
        Sidebar.Select(_navAnalyses);
        PageHost.Content = _analyses.Value;
        _analyses.Value.FilterSource(sourceId);
    }

    public void ShowSettings(string? tab = null)
    {
        Sidebar.Select(_navSettings);
        PageHost.Content = _settings.Value;
        if (tab is not null)
        {
            _settings.Value.SelectTab(tab);
        }
    }

    public void ShowAbout()
    {
        Sidebar.Select(null);
        PageHost.Content = _about.Value;
    }

    /// <summary>The tray's "Analysieren": the map of the source, and its analysis starts.</summary>
    public void ScanSource(Guid sourceId) => _ = ScanSourceAsync(sourceId);

    public async Task ScanSourceAsync(Guid sourceId)
    {
        ShowMap(sourceId);
        await _map.ScanAsync(sourceId);
    }

    /// <summary>The person closes the window. Not so when ThixSpace ends, and when the system logs off or restarts: a window that stays open would refuse that for the whole computer.</summary>
    internal static bool HidesInsteadOfClosing(WindowCloseReason reason, bool isExiting) =>
        !isExiting && reason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown);

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // The X (and Alt+F4) only hides: ThixSpace keeps running in the tray / menu bar – unless "Anwendung ins Tray minimieren" is off:
        // then it ends.
        if (HidesInsteadOfClosing(e.CloseReason, IsExiting))
        {
            e.Cancel = true;
            CloseToTrayOrExit();
        }

        base.OnClosing(e);
    }

    /// <summary>
    /// Raised when closing the window should end ThixSpace ("Anwendung ins Tray minimieren" is off); App ends it. Tests listen here instead of
    /// ending the test host.
    /// </summary>
    public event EventHandler? ExitRequested;

    /// <summary>The X, Alt+F4 and Cmd+W: into the tray when "Anwendung ins Tray minimieren" is on (macOS: out of the Dock as well), else ThixSpace ends.</summary>
    public void CloseToTrayOrExit()
    {
        if (!TrayBehavior.MinimizeToTray)
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        Hide();
        TrayBehavior.ApplyDock(windowShown: false);
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        var withCommand = e.KeyModifiers.HasFlag(Ui.CommandKey.Modifier);
        switch (e.Key)
        {
            case Key.D1 when withCommand:
                e.Handled = true;
                ShowMap();
                break;
            case Key.D2 when withCommand:
                e.Handled = true;
                ShowSources();
                break;
            case Key.D3 when withCommand:
                e.Handled = true;
                ShowAnalyses();
                break;
            case Key.OemComma when withCommand:
                e.Handled = true;
                ShowSettings();
                break;
            case Key.B when withCommand:
                e.Handled = true;
                ToggleSidebar();
                break;
            case Key.N when withCommand:
                e.Handled = true;
                ShowSources(createNew: true);
                break;
            case Key.Escape when OwnedWindows.Count == 0 && PageHost.Content != _map && e.Source is not TextBox:
                e.Handled = true;
                ShowMap();
                break;
        }
    }

    private void OnNavInvoked(MatNavItem item)
    {
        if (item == _navSettings)
        {
            ShowSettings();
        }
        else if (item == _navSources)
        {
            ShowSources();
        }
        else if (item == _navAnalyses)
        {
            ShowAnalyses();
        }
        else
        {
            ShowMap();
        }
    }

    /// <summary>The cloud state at the foot of the menu (above the version); a waiting update is MatNav's own link.</summary>
    private void AddToMenuFoot()
    {
        CloudDot = new Ellipse { Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -2, -1) };
        CloudText = new TextBlock { FontSize = MatTokens.Type.FsSm, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170 };
        CloudStatus = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 0),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 9,
                Children = { new Panel { Children = { new MatIcon { Icon = "cloud", Size = 18 }, CloudDot } }, CloudText },
            },
        }.Themed("MatButton.Ghost");
        CloudStatus.Click += (_, _) => ShowSettings(SettingsPage.CloudTab);
        Sidebar.Foot = new StackPanel { Spacing = 10, Margin = new Thickness(0, 12, 0, 10), Children = { CloudStatus } };
    }

    private void ApplySidebar()
    {
        var folded = IsSidebarCollapsed;
        CloudText.IsVisible = !folded;
        CloudStatus.HorizontalContentAlignment = folded ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        Sidebar.UpdateVersion = UpdateService.LastResult is { IsUpdateAvailable: true, Manifest: { } manifest } ? manifest.Version : null;
        RefreshCloudStatus();
    }

    private void RefreshCloudStatus()
    {
        var cloud = SettingsService.Get().Cloud;
        var status = SyncService.Status;
        (CloudText.Text, var dot) = status.State switch
        {
            CloudState.Online => (F("Synchronisiert · {0}", "Synced · {0}", cloud.UserName), "Mat.Success"),
            CloudState.Syncing => (T("Synchronisiere …", "Syncing …"), "Mat.Accent"),
            CloudState.Connecting => (T("Verbinde …", "Connecting …"), "Mat.Accent"),
            CloudState.Offline => (T("Cloud nicht erreichbar", "Cloud not reachable"), "Mat.Warning"),
            CloudState.SignedOut => (T("Abgemeldet – neu anmelden", "Signed out – sign in again"), "Mat.Danger"),
            _ => cloud.IsConnected ? (T("Cloud verbunden", "Cloud connected"), "Mat.Success") : (T("Mit Cloud verbinden", "Connect to the cloud"), (string?)null),
        };
        CloudDot.IsVisible = dot is not null;
        if (dot is not null)
        {
            CloudDot.Use(Shape.FillProperty, dot);
        }

        var tip = status.LastSync is { } last ? F("{0} (zuletzt {1:T})", "{0} (last {1:T})", status.Message, last) : status.Message;
        ToolTip.SetTip(CloudStatus, IsSidebarCollapsed ? $"{CloudText.Text}\n{tip}" : tip);
        AutomationProperties.SetName(CloudStatus, CloudText.Text);
    }

    /// <summary>The running analysis in the middle of the title bar: its source, how far, how much so far.</summary>
    private void RefreshScanStatus()
    {
        if (ScanService.Current is not { } job)
        {
            ScanStatus.IsVisible = false;
            return;
        }

        var progress = job.Progress;
        ScanStatus.IsVisible = true;
        ScanProgress.IsIndeterminate = progress.ExpectedBytes is not > 0;
        if (progress.ExpectedBytes is { } expected and > 0)
        {
            ScanProgress.Value = Math.Clamp((double)progress.Bytes / expected, 0, 1);
        }

        ScanText.Text = F("Analysiere {0} · {1} · {2} Dateien", progress.Files == 1 ? "Analyzing {0} · {1} · {2} file" : "Analyzing {0} · {1} · {2} files", job.Source.Name, Ui.FormatSize(progress.Bytes), Ui.FormatCount(progress.Files));
        ToolTip.SetTip(ScanStatus, T("Zur Karte", "To the map"));
    }

    private void OnScanStatusClick(object? sender, RoutedEventArgs e)
    {
        if (ScanService.Current is { } job)
        {
            ShowMap(job.SourceId);
        }
    }
}
