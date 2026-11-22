using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;

namespace ThixSpace.Core.Business;

/// <summary>
/// The sample data of the pictures (README, MatDesign, the launcher's store) and of the UI tests: Anna's PC with its drive C: analysed
/// three times (Videos grow, an ISO arrives in Downloads, the temporary files shrink), a NAS share with photos and the MacBook of
/// another device. Made up and the same in every run (fixed random seed); only ever written into a temporary data folder.
/// </summary>
public static class SampleSpace
{
    public static readonly Guid DriveId = new("6f1d8a5e-0c1b-4e1a-9d58-31c0f4d2a001");
    public static readonly Guid NasId = new("6f1d8a5e-0c1b-4e1a-9d58-31c0f4d2a002");
    public static readonly Guid MacId = new("6f1d8a5e-0c1b-4e1a-9d58-31c0f4d2a003");

    private const long KB = 1024;
    private const long MB = 1024 * KB;
    private const long GB = 1024 * MB;

    /// <summary>Fills the (temporary) data folder: sources and analyses, the newest of C: with its whole tree in memory.</summary>
    public static void Create()
    {
        if (!AppPaths.HasOverride)
        {
            throw new InvalidOperationException("The sample data is only written into a folder of its own (THIXSPACE_DATA_DIR or a test folder).");
        }

        var now = AppClock.UtcNow;
        var machine = AppInfo.MachineName;
        var windows = !OperatingSystem.IsMacOS();
        AddSource(new ScanSource { Id = DriveId, Name = windows ? "System (C:)" : "Macintosh HD", Kind = SourceKind.Local, Path = windows ? @"C:\" : "/", DeviceName = machine, CreateDate = now.AddDays(-30), UpdateDate = now.AddDays(-30) });
        AddSource(new ScanSource { Id = NasId, Name = "NAS Fotos", Kind = SourceKind.Smb, Path = windows ? @"\\nas\fotos" : "smb://nas/fotos", UserName = "anna", CreateDate = now.AddDays(-20), UpdateDate = now.AddDays(-20) });
        AddSource(new ScanSource { Id = MacId, Name = "MacBook", Kind = SourceKind.Local, Path = "/", DeviceName = "ANNAS-MACBOOK", CreateDate = now.AddDays(-12), UpdateDate = now.AddDays(-12) });

        AddAnalysis(DriveId, "System (C:)", windows ? @"C:\" : "/", now.AddDays(-14).AddMinutes(-12), Drive(0, windows), machine, 476 * GB);
        AddAnalysis(DriveId, "System (C:)", windows ? @"C:\" : "/", now.AddDays(-7).AddMinutes(-31), Drive(1, windows), machine, 476 * GB);
        AddAnalysis(DriveId, "System (C:)", windows ? @"C:\" : "/", now.AddMinutes(-12), Drive(2, windows), machine, 476 * GB);
        AddAnalysis(NasId, "NAS Fotos", windows ? @"\\nas\fotos" : "smb://nas/fotos", now.AddDays(-3), Photos(0, windows ? @"\\nas\fotos" : "/Volumes/fotos"), machine, null);
        AddAnalysis(NasId, "NAS Fotos", windows ? @"\\nas\fotos" : "smb://nas/fotos", now.AddHours(-5), Photos(1, windows ? @"\\nas\fotos" : "/Volumes/fotos"), machine, null);
        AddAnalysis(MacId, "MacBook", "/", now.AddDays(-2), Mac(), "ANNAS-MACBOOK", 994 * GB);
        SourceService.Refresh();
        AnalysisService.Refresh();
    }

    private static void AddSource(ScanSource source) => SpaceStore.SaveSource(source with { SyncState = SyncState.Synced }, protectedPassword: null);

    private static void AddAnalysis(Guid sourceId, string name, string path, DateTimeOffset started, ScanNode tree, string device, long? volume)
    {
        Totals(tree);
        tree.SortBySize();
        var analysis = new Analysis
        {
            SourceId = sourceId,
            SourceName = name,
            Path = path,
            StartedAt = started,
            FinishedAt = started.AddSeconds(38 + tree.FileCount % 60),
            TotalBytes = tree.Size,
            FileCount = tree.FileCount,
            FolderCount = tree.FolderCount,
            SkippedCount = sourceId == DriveId ? 3 : 0,
            VolumeTotalBytes = volume,
            VolumeFreeBytes = volume is { } total ? total - tree.Size - 9 * GB : null,
            DeviceName = device,
        };
        AnalysisService.Add(analysis, tree);
    }

    /// <summary>C: at three points in time (0 oldest … 2 newest).</summary>
    private static ScanNode Drive(int step, bool windows)
    {
        var random = new Random(7);
        var root = new ScanNode(windows ? @"C:\" : "/", NodeKind.Folder);
        if (windows)
        {
            var system = Folder(root, "Windows");
            Files(Folder(system, "System32"), random, 2400, "dll", 60 * KB, 6 * MB);
            Files(Folder(system, "WinSxS"), random, 1800, "dll", 200 * KB, 12 * MB);
            Files(Folder(system, "Installer"), random, 60, "msi", 20 * MB, 300 * MB);
            Files(Folder(system, "Fonts"), random, 300, "ttf", 50 * KB, 8 * MB);
            File(root, "pagefile.sys", 16 * GB);
            File(root, "hiberfil.sys", 6 * GB + 412 * MB);
            var programs = Folder(root, "Program Files");
            foreach (var (app, size) in new[] { ("Adobe", 9 * GB), ("Microsoft Office", 4 * GB), ("Steam", 3 * GB), ("JetBrains", 3 * GB), ("Mozilla Firefox", 300 * MB), ("Git", 420 * MB) })
            {
                Spread(Folder(programs, app), random, size, ["exe", "dll", "pak", "dat"]);
            }

            Spread(Folder(Folder(root, "ProgramData"), "Package Cache"), random, 5 * GB, ["msi", "cab", "exe"]);
        }

        var users = Folder(root, windows ? "Users" : "Users");
        var anna = Folder(users, windows ? "Anna" : "anna");
        var videos = Folder(anna, windows ? "Videos" : "Movies");
        Files(Folder(videos, "Urlaub 2026"), random, 24 + step * 9, "mp4", 400 * MB, 3 * GB);
        Files(Folder(videos, "Familie"), random, 18, "mov", 300 * MB, 2 * GB);
        if (step >= 1)
        {
            Files(Folder(videos, "Hochzeit Lisa"), random, 12 + step * 6, "mp4", 800 * MB, 4 * GB);
        }

        var pictures = Folder(anna, windows ? "Pictures" : "Pictures");
        foreach (var year in new[] { "2023", "2024", "2025", "2026" })
        {
            Files(Folder(pictures, year), random, 900 + (year == "2026" ? step * 260 : 0), "jpg", 2 * MB, 9 * MB);
        }

        Files(Folder(pictures, "RAW"), random, 400, "cr3", 25 * MB, 45 * MB);
        var music = Folder(anna, "Music");
        Files(music, random, 1400, "flac", 15 * MB, 60 * MB);
        var documents = Folder(anna, "Documents");
        Files(Folder(documents, "Rechnungen"), random, 600, "pdf", 80 * KB, 2 * MB);
        Files(Folder(documents, "Steuer"), random, 220, "pdf", 100 * KB, 4 * MB);
        Files(Folder(documents, "Studium"), random, 380, "docx", 40 * KB, 9 * MB);
        Files(Folder(documents, "Outlook"), random, 2, "pst", 3 * GB, 6 * GB);
        var downloads = Folder(anna, "Downloads");
        Files(downloads, random, 140, "zip", 1 * MB, 400 * MB);
        Files(downloads, random, 60, "exe", 5 * MB, 200 * MB);
        if (step == 2)
        {
            File(downloads, "ubuntu-26.04-desktop-amd64.iso", 6 * GB + 230 * MB);
            File(downloads, "Projektvideo Rohschnitt.mov", 11 * GB + 512 * MB);
        }

        var code = Folder(anna, "Source");
        foreach (var project in new[] { "ThixSpace", "Homepage", "Fotobuch" })
        {
            var folder = Folder(code, project);
            Files(Folder(folder, "src"), random, 300, "cs", 2 * KB, 80 * KB);
            Spread(Folder(folder, "node_modules"), random, 600 * MB, ["js", "json", "ts", "map"]);
            Files(Folder(folder, "bin"), random, 80, "dll", 50 * KB, 8 * MB);
        }

        var appData = Folder(Folder(anna, windows ? "AppData" : "Library"), windows ? "Local" : "Caches");
        Files(Folder(appData, "Temp"), random, step == 2 ? 300 : 2600, "tmp", 200 * KB, 30 * MB);
        Spread(Folder(appData, "Google"), random, 3 * GB, ["db", "cache", "log"]);
        Spread(Folder(appData, "Packages"), random, 5 * GB + step * GB, ["dat", "db", "pak"]);
        Spread(Folder(appData, "Docker"), random, 22 * GB, ["vhdx"]);
        return root;
    }

    private static ScanNode Photos(int step, string rootPath)
    {
        var random = new Random(11);
        var root = new ScanNode(rootPath, NodeKind.Folder);
        foreach (var year in Enumerable.Range(2012, 15))
        {
            var folder = Folder(root, year.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Files(folder, random, 700 + (year - 2012) * 120 + (year == 2026 ? step * 500 : 0), "jpg", 3 * MB, 12 * MB);
            Files(folder, random, 20 + (year - 2012) * 6, "mp4", 100 * MB, 1 * GB);
        }

        Files(Folder(root, "Archiv"), random, 40, "zip", 1 * GB, 4 * GB);
        return root;
    }

    private static ScanNode Mac()
    {
        var random = new Random(5);
        var root = new ScanNode("/", NodeKind.Folder);
        Spread(Folder(root, "Applications"), random, 48 * GB, ["app", "dylib", "framework"]);
        var user = Folder(Folder(root, "Users"), "anna");
        Files(Folder(user, "Movies"), random, 80, "mov", 500 * MB, 6 * GB);
        Files(Folder(user, "Pictures"), random, 4000, "heic", 2 * MB, 6 * MB);
        Spread(Folder(Folder(user, "Library"), "Caches"), random, 18 * GB, ["cache", "db", "dat"]);
        Files(Folder(user, "Documents"), random, 900, "pdf", 100 * KB, 12 * MB);
        Spread(Folder(root, "System"), random, 14 * GB, ["dylib", "bin", "plist"]);
        return root;
    }

    private static ScanNode Folder(ScanNode parent, string name)
    {
        if (parent.FindChild(name) is { } existing)
        {
            return existing;
        }

        var folder = new ScanNode(name, NodeKind.Folder, parent) { LastWriteUtc = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc) };
        parent.AddChild(folder);
        return folder;
    }

    private static void File(ScanNode parent, string name, long size)
    {
        parent.AddChild(new ScanNode(name, NodeKind.File, parent) { Size = size, FileCount = 1, LastWriteUtc = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc) });
    }

    private static void Files(ScanNode folder, Random random, int count, string extension, long min, long max)
    {
        for (var index = 0; index < count; index++)
        {
            // most files are small, a few are large (a skewed distribution, as on a real drive)
            var t = Math.Pow(random.NextDouble(), 3);
            var size = (long)(min + (max - min) * t);
            File(folder, $"{Prefix(extension)}_{index + 1:0000}.{extension}", size);
        }
    }

    /// <summary>About <paramref name="total"/> bytes in a few subfolders with files of the given kinds.</summary>
    private static void Spread(ScanNode folder, Random random, long total, string[] extensions)
    {
        var left = total;
        var part = 0;
        while (left > 0)
        {
            var sub = Folder(folder, part % 3 == 0 ? "data" : part % 3 == 1 ? "bin" : "resources");
            var size = Math.Min(left, (long)(total * (0.02 + random.NextDouble() * 0.18)));
            File(sub, $"{Prefix(extensions[part % extensions.Length])}_{part + 1:000}.{extensions[part % extensions.Length]}", Math.Max(1, size));
            left -= size;
            part++;
        }
    }

    private static string Prefix(string extension) => extension switch
    {
        "jpg" or "heic" or "cr3" => "IMG",
        "mp4" or "mov" => "VID",
        "flac" => "Track",
        "pdf" or "docx" => "Dokument",
        "tmp" => "~tmp",
        "dll" or "exe" => "lib",
        _ => "file",
    };

    /// <summary>Sizes and counts of every folder from what is inside.</summary>
    private static void Totals(ScanNode node)
    {
        if (!node.IsFolder)
        {
            return;
        }

        long size = 0, files = 0, folders = 0;
        foreach (var child in node.Children)
        {
            Totals(child);
            size += child.Size;
            files += child.FileCount;
            folders += child.FolderCount + (child.IsFolder ? 1 : 0);
        }

        node.Size = size;
        node.FileCount = files;
        node.FolderCount = folders;
    }
}
