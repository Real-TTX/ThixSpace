using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MatDesktop;
using ThixSpace.Core.Business;
using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;
using ThixSpace.Pages;

[assembly: AvaloniaTestApplication(typeof(ThixSpace.Tests.UiTestApp))]

namespace ThixSpace.Tests;

/// <summary>The real app (App.axaml, themes, pages) rendered headless with Skia: real pixels, no screen needed.</summary>
public static class UiTestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>
/// The main window driven like a user would (the map, the lists, the forms, deleting) and screenshots of every page in light and dark
/// (set THIXSPACE_SCREENSHOTS to a folder to keep them; docs/images has the ones of the README, from the snapshot command).
/// </summary>
public sealed class UiTests
{
    private static readonly string? ShotFolder = Environment.GetEnvironmentVariable("THIXSPACE_SCREENSHOTS");

    [AvaloniaFact]
    public void Anwendung_ins_Tray_minimieren_turned_off_takes_the_tray_icon_away_and_closing_ends_ThixSpace()
    {
        using var data = new TestData();
        var icon = new Avalonia.Controls.TrayIcon();
        Avalonia.Controls.TrayIcon.SetIcons(Application.Current!, [icon]);
        // not HiddenOnExit: this test counts the ends App would do and keeps its window
        var window = new MainWindow { Width = 1360, Height = 860 };
        window.ShowFromTray();
        Settle(window);
        var exits = 0;
        window.ExitRequested += (_, _) => exits++;
        try
        {
            // off by default (ThixSpace is an ordinary program): no icon, the X ends ThixSpace instead of hiding into a tray that is not there
            Assert.False(SettingsService.Get().MinimizeToTray);
            TrayBehavior.ApplyTrayIcon();
            Assert.False(icon.IsVisible);
            window.ShowSettings();
            Settle(window);
            var page = window.SettingsPage;
            Assert.False(page.TraySwitch.IsChecked);
            Assert.Contains("Schließen beendet ThixSpace", page.TrayRow.Description);
            window.Close();
            Settle(window);
            Assert.Equal(1, exits);
            Assert.True(window.IsVisible);

            // turned on in Einstellungen › Allgemein: the icon is there, the X only hides
            page.TraySwitch.IsChecked = true;
            Settle(window);
            Assert.True(SettingsService.Get().MinimizeToTray);
            TrayBehavior.ApplyTrayIcon();
            Assert.True(icon.IsVisible);
            window.Close();
            Settle(window);
            Assert.False(window.IsVisible);
            Assert.Equal(1, exits);

            // off again: the icon goes, the title bar's close ends ThixSpace
            window.ShowFromTray();
            Settle(window);
            page.TraySwitch.IsChecked = false;
            Settle(window);
            Assert.False(SettingsService.Get().MinimizeToTray);
            TrayBehavior.ApplyTrayIcon();
            Assert.False(icon.IsVisible);
            window.CloseToTrayOrExit();
            Settle(window);
            Assert.Equal(2, exits);
            Assert.True(window.IsVisible);
        }
        finally
        {
            Avalonia.Controls.TrayIcon.SetIcons(Application.Current!, []);
            icon.Dispose();
            window.Hide();
        }
    }

    [AvaloniaFact]
    public void The_map_shows_the_newest_analysis_and_the_list_and_the_map_choose_the_same_thing()
    {
        using var data = new TestData();
        SampleSpace.Create();
        var window = Open();
        window.ShowMap(SampleSpace.DriveId);
        WaitUntil(window, () => window.MapPage.Map.Tiles.Count > 100);

        var map = window.MapPage;
        Assert.Equal(AnalysisService.Latest(SampleSpace.DriveId)!.Id, map.Analysis!.Id);
        Assert.True(map.Map.Tiles.Count > 100, $"{map.Map.Tiles.Count} tiles");
        Save(window, "map");

        // A click on a tile chooses it in the list too (the folders above it open).
        var tile = map.Map.Tiles.Where(candidate => candidate.IsLeaf && candidate.Node.IsFile).MaxBy(candidate => candidate.Width * candidate.Height);
        var point = map.Map.TranslatePoint(new Point(tile.X + tile.Width / 2, tile.Y + tile.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Settle(window);
        Assert.Same(tile.Node, map.Selected);
        Assert.Same(tile.Node, (map.Tree.ListBox.SelectedItem as Controls.NodeRow)?.Node);

        // Zooming into a folder: the map shows only it, Backspace goes up again.
        var users = map.MapRoot!.FindChild("Users")!;
        map.SelectNode(users);
        Settle(window);
        (map.Tree.ListBox.ContainerFromItem(map.Tree.ListBox.SelectedItem!) as Control)!.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle(window);
        Assert.Same(users, map.MapRoot);
        map.Map.Focus();
        window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        Settle(window);
        Assert.True(map.MapRoot!.IsRoot);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Analysing_a_folder_shows_it_on_the_map_and_deleting_frees_its_room()
    {
        using var data = new TestData();
        var folder = data.MakeTree("projekt", new Dictionary<string, int> { ["Videos/clip.mp4"] = 400_000, ["Videos/kurz.mp4"] = 50_000, ["readme.md"] = 2_000 });
        var source = SourceService.Create(new SourceInput("Projekt", SourceKind.Local, folder));
        SettingsService.Update(settings => settings with { ConfirmDelete = false });
        var window = Open();

        await window.ScanSourceAsync(source.Id);
        WaitUntil(window, () => window.MapPage.Analysis is not null && window.MapPage.Map.Tiles.Count >= 3);
        var map = window.MapPage;
        Assert.Equal(452_000, map.MapRoot!.Size);
        Assert.Contains("Analyse fertig", map.Message.Text);

        var clip = map.MapRoot.FindByKey("Videos/clip.mp4")!;
        var clipPath = clip.FullPath;
        map.SelectNode(clip);
        map.Map.Focus();
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        WaitUntil(window, () => map.Message.Text?.Contains("Papierkorb", StringComparison.Ordinal) == true);
        Assert.Equal(("trash", clipPath), Assert.Single(data.Actions));
        Assert.False(File.Exists(Path.Combine(folder, "Videos", "clip.mp4")));
        Assert.Equal(52_000, map.MapRoot.Size);
        Assert.Null(map.MapRoot.FindByKey("Videos/clip.mp4"));
        Save(window, "map-after-delete");
        window.Close();
    }

    [AvaloniaFact]
    public void The_source_form_hides_what_a_local_source_does_not_need_and_shows_errors_at_their_field()
    {
        using var data = new TestData();
        var window = Open();
        window.ShowSources(createNew: true);
        Settle(window);
        var form = window.SourcesPage.Form;

        Assert.False(form.ShareFields.IsVisible, "a local source has no user name or password");
        form.KindChoice.SelectedIndex = (int)SourceKind.Smb;
        Settle(window);
        Assert.True(form.ShareFields.IsVisible);
        Save(window, "source-share");

        form.KindChoice.SelectedIndex = (int)SourceKind.Local;
        form.NameBox.Text = "";
        form.PathBox.Text = Path.Combine(data.Folder, "gibt-es-nicht");
        form.NameBox.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle(window);
        Assert.Equal("Bitte einen Namen angeben.", FieldError(form, "Name"));
        Assert.Empty(SourceService.List());

        form.NameBox.Text = "Daten";
        form.PathBox.Text = data.Folder;
        form.NameBox.Focus();
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Settle(window);
        Assert.Equal("Daten", Assert.Single(SourceService.List()).Name);
        Assert.Equal(1, window.SourcesPage.List.ItemCount);
        window.Close();
    }

    [AvaloniaFact]
    public void Every_page_renders_in_light_and_dark_and_the_keys_switch_the_sections()
    {
        using var data = new TestData();
        SampleSpace.Create();
        var window = Open();
        foreach (var theme in new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark })
        {
            Application.Current!.RequestedThemeVariant = theme;
            window.KeyPressQwerty(PhysicalKey.Digit1, CommandModifier);
            Settle(window, waitLonger: true);
            Assert.IsType<MapPage>(window.CurrentPage);
            Save(window, $"map-{theme}");
            window.KeyPressQwerty(PhysicalKey.Digit2, CommandModifier);
            Settle(window);
            Assert.IsType<SourcesPage>(window.CurrentPage);
            Save(window, $"sources-{theme}");
            window.KeyPressQwerty(PhysicalKey.Digit3, CommandModifier);
            Settle(window);
            Assert.IsType<AnalysesPage>(window.CurrentPage);
            Assert.Equal(6, window.AnalysesPage.List.ItemCount);
            Save(window, $"analyses-{theme}");
            window.KeyPressQwerty(PhysicalKey.Comma, CommandModifier);
            Settle(window);
            Assert.IsType<SettingsPage>(window.CurrentPage);
            Save(window, $"settings-{theme}");
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Settle(window);
            Assert.IsType<MapPage>(window.CurrentPage);
        }

        Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
        window.Close();
    }

    [AvaloniaFact]
    public void The_snapshot_draws_every_window_in_light_and_dark_at_its_natural_size()
    {
        using var data = new TestData();
        var folder = Path.Combine(data.Folder, "snapshot");
        var report = Snapshot.Render(folder);

        // Every picture is written – only the setup assistant is left out where it does not exist (macOS).
        Assert.Equal(Snapshot.FileNames.Order(), report.Written.Concat(report.Skipped.Select(skipped => skipped.File)).Order());
        Assert.All(report.Skipped, skipped => Assert.StartsWith("setup-", skipped.File));
        if (OperatingSystem.IsWindows())
        {
            Assert.Empty(report.Skipped);
        }

        foreach (var name in report.Written)
        {
            Assert.True(new FileInfo(Path.Combine(folder, name)).Length > 0, name);
        }

        // 1x, the size the windows have on screen; the pictures the launcher's store shows are there.
        Assert.Equal((1280, 820), PictureSize(folder, "main-map-dark.png"));
        Assert.Contains("main-sources-light.png", report.Written);
        Assert.Contains("main-analyses-light.png", report.Written);
        Assert.Equal((64, 64), PictureSize(folder, "tray-icon-windows-scanning.png"));

        // Clock, version and computer name run and read as before.
        Assert.Null(AppClock.Pinned);
        Assert.NotEqual(Snapshot.Version, AppInfo.Version);
    }

    [AvaloniaFact]
    public void The_window_starts_where_it_was_and_centred_in_its_default_size_when_that_is_off_the_screens()
    {
        using var data = new TestData();
        var probe = new MainWindow();
        var screen = probe.ScreenAreas().Single(area => area.IsPrimary);
        probe.Close();

        // on the screen: where it was, and a move, a resize and maximising are remembered
        SettingsService.Remember(settings => settings with { WindowX = screen.X + 30, WindowY = screen.Y + 20 });
        var window = Open(900, 600);
        Assert.Equal(new PixelPoint(screen.X + 30, screen.Y + 20), window.Position);
        Assert.Equal((900d, 600d), (window.Width, window.Height));

        window.Position = new PixelPoint(screen.X + 50, screen.Y + 40);
        window.Width = 1000;
        Settle(window);
        window.CapturePlacement();
        window.WindowState = WindowState.Maximized;
        Settle(window);
        window.CapturePlacement();
        var saved = SettingsService.Get();
        Assert.Equal((screen.X + 50, screen.Y + 40, 1000d, 600d, "Maximized"), (saved.WindowX, saved.WindowY, saved.WindowWidth, saved.WindowHeight, saved.WindowMode));
        window.Close();

        // on a screen that is gone: maximised again, its normal bounds the default size centred on the primary screen
        SettingsService.Remember(settings => settings with { WindowX = screen.Right + 4000, WindowY = screen.Y, WindowWidth = 2400, WindowHeight = 1500 });
        var again = new MainWindow();
        var defaults = new AppSettings();
        var height = Math.Min(defaults.WindowHeight, screen.Height / screen.Scaling);
        Assert.Equal(WindowState.Maximized, again.WindowState);
        Assert.Equal((defaults.WindowWidth, height), (again.Width, again.Height));
        Assert.True(MatWindowPlacement.IsVisible(again.Position.X, again.Position.Y, again.Width, again.Height, [screen]));

        // normal and off the screens: centred in the default size
        SettingsService.Remember(settings => settings with { WindowMode = "Normal" });
        var normal = new MainWindow();
        Assert.Equal(WindowState.Normal, normal.WindowState);
        Assert.Equal((defaults.WindowWidth, height), (normal.Width, normal.Height));
        Assert.Equal(screen.X + ((screen.Width - (int)Math.Round(defaults.WindowWidth * screen.Scaling)) / 2), normal.Position.X);
        again.Close();
        normal.Close();
    }

    [AvaloniaFact]
    public void The_version_reads_the_same_everywhere()
    {
        using var data = new TestData();
        var expected = MatVersion.Format(AppInfo.Version, AppInfo.Channel);
        Assert.Matches(@"^Version \S+ · (release|nightly|local)$", expected);

        // SETUP-07: at the foot of the menu (it opens About), in About and in the footer of the setup.
        var window = Open();
        Assert.Equal(expected, window.Sidebar.VersionText);
        window.VersionButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.Equal(expected, Assert.IsType<AboutPage>(window.CurrentPage).VersionText.Text);
        window.Close();

        if (OperatingSystem.IsWindows())
        {
            foreach (var (uninstall, update) in new[] { (false, false), (false, true), (true, false) })
            {
                var setup = Setup.ThixSpaceSetup.Create(uninstall, update, AppInfo.Version, @"C:\Users\Anna\AppData\Local\Programs\ThixSpace", _ => Task.CompletedTask);
                Assert.Equal(expected, setup.VersionText.Text);
            }
        }
    }

    [AvaloniaFact]
    public void The_tray_menu_has_the_order_of_every_tray()
    {
        using var data = new TestData();
        SampleSpace.Create();
        using var tray = new Tray.TrayIcon(App.Instance);
        var roles = tray.Menu.Build().Select(entry => entry.Role).ToList();

        // TRAY-01: name and version, the state, Open, ThixSpace's own items, Settings and the log folder, Quit last; no Uninstall.
        Assert.Equal(
            [MatTrayRole.Title, MatTrayRole.State, MatTrayRole.Separator, MatTrayRole.Open, MatTrayRole.Separator],
            roles.Take(5));
        Assert.Equal([MatTrayRole.Settings, MatTrayRole.LogFolder, MatTrayRole.Separator, MatTrayRole.Quit], roles.TakeLast(4));
        var entries = tray.Menu.Build();
        Assert.Equal($"ThixSpace {AppInfo.Version}", entries[0].Text);
        Assert.Equal("ThixSpace öffnen", entries[3].Text);
        Assert.Contains(entries, entry => entry.Role == MatTrayRole.Own && entry.Text.StartsWith("System (C:)", StringComparison.Ordinal) || entry.Text.StartsWith("Macintosh HD", StringComparison.Ordinal));
        Assert.Equal("Beenden", entries[^1].Text);

        // An update waiting adds "Update installieren …" before the separator above Quit.
        tray.SetUpdateAvailable(true);
        Assert.Equal(MatTrayRole.InstallUpdate, tray.Menu.Build()[^3].Role);
    }

    [Fact]
    public void No_window_writes_a_colour_of_its_own()
    {
        // DESK-02: every colour of the chrome comes from MatDesktop's theme; the one value ThixSpace gives is its accent (App.Accent). The
        // colours of the DATA on the map (the kinds of files, growth and shrinkage) are the validated palette in Core (FileCategories).
        var source = Path.Combine(Repository.Root, "src", "ThixSpace");
        var files = Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".axaml", StringComparison.Ordinal))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}MatDesktop{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        var literal = new System.Text.RegularExpressions.Regex(@"#[0-9A-Fa-f]{6}\b|#[0-9A-Fa-f]{8}\b|\bColor\.(Parse|FromRgb|FromArgb)|\bColors\.\w+|\bBrushes\.\w+");
        var findings = files
            .SelectMany(file => File.ReadAllLines(file).Select((line, index) => (file, line, index)))
            .Where(item => literal.IsMatch(item.line) && !item.line.Contains("public const string Accent", StringComparison.Ordinal))
            .Select(item => $"{Path.GetRelativePath(source, item.file)}:{item.index + 1}: {item.line.Trim()}")
            .ToList();
        Assert.Empty(findings);
    }

    [Fact]
    public void The_copy_of_MatDesktop_is_unchanged()
    {
        // MatDesktop is copied from MatDesign (node tools/matdesktop-copy.js src/ThixSpace there) and never edited here: every
        // file matches the hash its manifest names.
        var folder = Path.Combine(Repository.Root, "src", "ThixSpace", "MatDesktop");
        var lines = File.ReadAllLines(Path.Combine(folder, "matdesktop.version"));
        Assert.StartsWith("MatDesktop ", lines[0]);
        foreach (var line in lines.Skip(1).Where(line => line.Length > 0))
        {
            var (hash, file) = (line[..64], line[66..]);
            var text = File.ReadAllText(Path.Combine(folder, file)).Replace("\r\n", "\n", StringComparison.Ordinal);
            var actual = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
            Assert.True(hash == actual, $"MatDesktop/{file} was changed: copy it again from MatDesign instead of editing it");
        }
    }

    [Fact]
    public void The_copy_of_the_MatCloud_contract_is_unchanged()
    {
        // The contract of MatCloud is copied from there (node ../MatCloud/tools/contract-copy.js src/ThixSpace.Core) and never edited here:
        // every file matches the hash its manifest names (SHA-256 of the text with LF line ends, the header line included), and the folder
        // has no file the manifest does not name.
        var folder = Path.Combine(Repository.Root, "src", "ThixSpace.Core", "MatCloud");
        var lines = File.ReadAllLines(Path.Combine(folder, "matcloud.version"));
        Assert.StartsWith("MatCloud.Contract ", lines[0]);
        var listed = new List<string>();
        foreach (var line in lines.Skip(1).Where(line => line.Length > 0))
        {
            var (hash, file) = (line[..64], line[66..]);
            listed.Add(file);
            var text = File.ReadAllText(Path.Combine(folder, file)).Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.StartsWith("// MatCloud.Contract ", text);
            var actual = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
            Assert.True(hash == actual, $"MatCloud/{file} was changed: copy the contract again from MatCloud instead of editing it");
        }

        var present = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'));
        Assert.Equal(listed.Order(), present.Order());
    }


    private static string? FieldError(Control root, string field) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<MatFormField>()
            .First(candidate => ThixSpace.Controls.FormErrors.GetField(candidate) == field).Error;

    private static (int Width, int Height) PictureSize(string folder, string name)
    {
        using var codec = SkiaSharp.SKCodec.Create(Path.Combine(folder, name));
        return (codec.Info.Width, codec.Info.Height);
    }

    private static RawInputModifiers CommandModifier => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static MainWindow Open(double width = 1360, double height = 860)
    {
        SettingsService.Remember(settings => settings with { WindowWidth = width, WindowHeight = height });
        var window = new MainWindow { Width = width, Height = height }.HiddenOnExit();
        window.ShowFromTray();
        window.Width = width;
        window.Height = height;
        Settle(window);
        return window;
    }

    /// <summary>Runs the dispatcher until the condition holds (background work), at most five seconds.</summary>
    private static void WaitUntil(Window window, Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            Settle(window);
        }
    }

    private static void Settle(Window window, bool waitLonger = false)
    {
        for (var round = 0; round < (waitLonger ? 30 : 8); round++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(waitLonger ? 30 : 15);
        }

        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void Save(Window window, string name)
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (ShotFolder is null)
        {
            return;
        }

        Directory.CreateDirectory(ShotFolder);
        frame.Save(Path.Combine(ShotFolder, $"{name}.png"));
    }
}
