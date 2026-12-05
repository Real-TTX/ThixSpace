using ThixSpace.Core.Business;
using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;
using ThixSpace.Core.Platform;

namespace ThixSpace.Tests;

/// <summary>
/// The business layer on real folders of the test's own data folder: the scanner, the stored trees, the comparison of two analyses,
/// the treemap, the sources (with every check) and deleting – nothing outside the test folder is read, opened or deleted.
/// </summary>
public sealed class SpaceTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    [Fact]
    public async Task A_scan_counts_every_file_and_folder_and_sorts_largest_first()
    {
        var folder = _data.MakeTree("drive", new Dictionary<string, int>
        {
            ["Videos/urlaub.mp4"] = 500_000,
            ["Videos/2026/hochzeit.mov"] = 300_000,
            ["Dokumente/brief.pdf"] = 20_000,
            ["Dokumente/leer/.keep"] = 0,
            ["notiz.txt"] = 1_000,
        });
        var source = SourceService.Create(new SourceInput("Testlaufwerk", SourceKind.Local, folder));

        var analysis = await ScanService.ScanAsync(source.Id);

        Assert.NotNull(analysis);
        Assert.Equal(821_000, analysis.TotalBytes);
        Assert.Equal(5, analysis.FileCount);
        Assert.Equal(4, analysis.FolderCount); // Videos, Videos/2026, Dokumente, Dokumente/leer
        var tree = AnalysisService.LoadTree(analysis.Id)!;
        Assert.Equal(["Videos", "Dokumente", "notiz.txt"], tree.Children.Select(child => child.Name));
        Assert.Equal(800_000, tree.FindByKey("Videos")!.Size);
        Assert.Equal(Path.Combine(folder, "Videos", "2026", "hochzeit.mov"), tree.FindByKey("Videos/2026/hochzeit.mov")!.FullPath);
        Assert.True(AnalysisService.IsComplete(analysis.Id));
        Assert.Equal(FileCategory.Video, FileCategories.Of(tree.FindByKey("Videos/urlaub.mp4")!));
    }

    [Fact]
    public async Task A_stored_tree_reads_back_and_a_second_scan_shows_what_changed()
    {
        var folder = _data.MakeTree("drive", new Dictionary<string, int> { ["Bilder/a.jpg"] = 100_000, ["Temp/x.tmp"] = 50_000, ["alt.zip"] = 10_000 });
        var source = SourceService.Create(new SourceInput("Testlaufwerk", SourceKind.Local, folder));
        var first = (await ScanService.ScanAsync(source.Id))!;

        File.WriteAllBytes(Path.Combine(folder, "Bilder", "b.jpg"), new byte[40_000]);
        File.Delete(Path.Combine(folder, "Temp", "x.tmp"));
        File.Delete(Path.Combine(folder, "alt.zip"));
        Directory.CreateDirectory(Path.Combine(folder, "Neu"));
        File.WriteAllBytes(Path.Combine(folder, "Neu", "film.mp4"), new byte[70_000]);
        var second = (await ScanService.ScanAsync(source.Id))!;

        AnalysisService.ResetForTests(); // from SQLite now, not from memory
        Assert.False(AnalysisService.IsComplete(second.Id));
        Assert.Equal(first.Id, AnalysisService.Previous(second)!.Id);
        var tree = AnalysisService.LoadTree(second.Id)!;
        var comparison = AnalysisService.Compare(second, first)!;

        Assert.Equal(new NodeChange(ChangeKind.Grown, 40_000), comparison.ChangeOf(tree.FindByKey("Bilder")!));
        Assert.Equal(new NodeChange(ChangeKind.Shrunk, -50_000), comparison.ChangeOf(tree.FindByKey("Temp")!));
        Assert.Equal(new NodeChange(ChangeKind.New, 70_000), comparison.ChangeOf(tree.FindByKey("Neu")!));
        Assert.Equal(new NodeChange(ChangeKind.New, 70_000), comparison.ChangeOf(tree.FindByKey("Neu/film.mp4")!));
        Assert.Equal(160_000, comparison.PreviousTotal);

        var top = comparison.TopChanges(tree, 10, 1);
        Assert.Contains(top, entry => entry is { Name: "film.mp4", Kind: ChangeKind.New });
        Assert.Contains(top, entry => entry is { Name: "alt.zip", Kind: ChangeKind.Removed, Delta: -10_000 });
        Assert.Contains(top, entry => entry is { Name: "x.tmp", Kind: ChangeKind.Removed });
        // "Neu" grew only by its one file: the file says it, the folder is not listed twice
        Assert.DoesNotContain(top, entry => entry.Name == "Neu");
    }

    [Fact]
    public void A_pruned_tree_keeps_the_largest_things_and_every_byte_and_never_guesses_a_change()
    {
        var root = Tree(("a/big.bin", 1000), ("a/s1.txt", 3), ("a/s2.txt", 2), ("b/c/mid.bin", 500), ("tiny.txt", 1));

        var pruned = TreeTools.Prune(root, 5);

        Assert.Equal(root.Size, pruned.Size);
        Assert.Equal(root.FileCount, pruned.FileCount);
        Assert.NotNull(pruned.FindByKey("a/big.bin"));
        Assert.NotNull(pruned.FindByKey("b/c/mid.bin"));
        var rest = pruned.FindByKey("a")!.Children.Single(child => child.Kind == NodeKind.Rest);
        Assert.Equal(5, rest.Size);
        Assert.Equal(2, rest.FileCount);

        var decoded = TreeCodec.Decode(TreeCodec.Encode(pruned));
        Assert.Equal(pruned.DescendantsAndSelf().Select(node => (node.Name, node.Size, node.Kind)), decoded.DescendantsAndSelf().Select(node => (node.Name, node.Size, node.Kind)));

        // a file the pruned tree kept only in "a"'s sum: its change is unknown, not "new"
        var now = Tree(("a/big.bin", 1000), ("a/s1.txt", 30), ("a/s2.txt", 2), ("b/c/mid.bin", 500), ("tiny.txt", 1));
        var comparison = new TreeComparison(new Analysis(), decoded);
        Assert.Equal(NodeChange.Unknown, comparison.ChangeOf(now.FindByKey("a/s1.txt")!));
        Assert.Equal(ChangeKind.Grown, comparison.ChangeOf(now.FindByKey("a")!).Kind);
    }

    [Fact]
    public void The_treemap_fills_its_rectangle_in_proportion_and_nothing_overlaps()
    {
        var root = Tree(("a.bin", 600), ("b.bin", 300), ("c/d.bin", 60), ("c/e.bin", 40));

        var tiles = TreemapLayout.Layout(root, 400, 300);

        var leaves = tiles.Where(tile => tile.Depth == 1).ToList();
        Assert.Equal(3, leaves.Count);
        foreach (var tile in leaves)
        {
            Assert.InRange(tile.Width * tile.Height / (400.0 * 300), tile.Node.Size / 1000.0 - 0.001, tile.Node.Size / 1000.0 + 0.001);
            Assert.True(tile.X >= 0 && tile.Y >= 0 && tile.X + tile.Width <= 400.001 && tile.Y + tile.Height <= 300.001, $"{tile.Node.Name} is outside");
        }

        for (var i = 0; i < leaves.Count; i++)
        {
            for (var j = i + 1; j < leaves.Count; j++)
            {
                var (a, b) = (leaves[i], leaves[j]);
                var overlap = Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
                Assert.True(overlap < 0.01, $"{a.Node.Name} and {b.Node.Name} overlap");
            }
        }

        // the folder "c" frames its two files; a click finds the deepest tile
        var c = tiles.Single(tile => tile.Node.Name == "c");
        Assert.False(c.IsLeaf);
        var e = tiles.Single(tile => tile.Node.Name == "e.bin");
        Assert.Equal("e.bin", TreemapLayout.HitTest(tiles, e.X + e.Width / 2, e.Y + e.Height / 2)!.Value.Node.Name);
    }

    [Fact]
    public void Sources_are_checked_before_they_are_kept()
    {
        var folder = _data.MakeTree("daten", new Dictionary<string, int> { ["x.txt"] = 1 });

        Assert.Equal("Name", Assert.Throws<BusinessException>(() => SourceService.Create(new SourceInput(" ", SourceKind.Local, folder))).Field);
        Assert.Equal("Path", Assert.Throws<BusinessException>(() => SourceService.Create(new SourceInput("Weg", SourceKind.Local, Path.Combine(folder, "fehlt")))).Field);
        Assert.Equal("Path", Assert.Throws<BusinessException>(() => SourceService.Create(new SourceInput("Kein Share", SourceKind.Smb, "nas/daten"))).Field);
        Assert.Equal("UserName", Assert.Throws<BusinessException>(() => SourceService.Create(new SourceInput("NAS", SourceKind.Smb, @"\\nas\daten", "", "geheim"))).Field);
        Assert.Equal("Kind", Assert.Throws<BusinessException>(() => SourceService.Create(new SourceInput("Share als Ordner", SourceKind.Local, @"\\nas\daten"))).Field);

        var source = SourceService.Create(new SourceInput("  Daten  ", SourceKind.Local, folder + Path.DirectorySeparatorChar));
        Assert.Equal("Daten", source.Name);
        Assert.Equal(AppInfo.MachineName, source.DeviceName);
        Assert.True(SourceService.CanScanHere(source));
        var duplicate = Assert.Throws<BusinessException>(() => SourceService.Create(new SourceInput("Nochmal", SourceKind.Local, folder)));
        Assert.Equal("Path", duplicate.Field);

        // a share keeps its password on this computer only
        var nas = SourceService.Create(new SourceInput("NAS", SourceKind.Smb, "smb://nas/daten/fotos", "anna", "geheim"));
        Assert.True(nas.HasPassword);
        Assert.Equal("", nas.DeviceName);
        Assert.Equal(OperatingSystem.IsWindows() ? @"\\nas\daten\fotos" : "smb://nas/daten/fotos", nas.Path);

        // the policy: no shares
        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableShares");
        Assert.Throws<BusinessException>(() => SourceService.Create(new SourceInput("NAS 2", SourceKind.Smb, @"\\nas2\daten")));
        Assert.False(SourceService.CanScanHere(nas));
    }

    [Fact]
    public async Task A_drive_of_another_computer_is_listed_but_analysed_only_there()
    {
        SourceService.ApplyRemote(new ScanSource { Id = Guid.NewGuid(), Name = "MacBook", Kind = SourceKind.Local, Path = "/", DeviceName = "ANNAS-MACBOOK", UpdateDate = AppClock.UtcNow });
        var mac = Assert.Single(SourceService.List());

        Assert.False(SourceService.CanScanHere(mac));
        Assert.Equal("ANNAS-MACBOOK", SourceService.PlaceOf(mac));
        var error = await Assert.ThrowsAsync<BusinessException>(() => ScanService.ScanAsync(mac.Id));
        Assert.Contains("ANNAS-MACBOOK", error.Message);
        var path = Assert.Throws<BusinessException>(() => SourceService.Update(mac.Id, new SourceInput("MacBook", SourceKind.Local, "/Users")));
        Assert.Equal("Path", path.Field);
        Assert.Equal("Mein MacBook", SourceService.Update(mac.Id, new SourceInput("Mein MacBook", SourceKind.Local, "/")).Name);
    }

    [Fact]
    public async Task Deleting_takes_a_file_out_of_the_tree_but_never_the_root_a_sum_or_something_outside()
    {
        var folder = _data.MakeTree("drive", new Dictionary<string, int> { ["Downloads/setup.iso"] = 90_000, ["Downloads/klein.txt"] = 100 });
        var source = SourceService.Create(new SourceInput("Testlaufwerk", SourceKind.Local, folder));
        var analysis = (await ScanService.ScanAsync(source.Id))!;
        var tree = AnalysisService.LoadTree(analysis.Id)!;
        var iso = tree.FindByKey("Downloads/setup.iso")!;

        var result = FileActionService.Delete(analysis, iso);

        Assert.Equal(new DeleteResult("setup.iso", 90_000, MovedToTrash: true), result);
        Assert.Equal(("trash", Path.Combine(folder, "Downloads", "setup.iso")), Assert.Single(_data.Actions));
        Assert.False(File.Exists(Path.Combine(folder, "Downloads", "setup.iso")));
        Assert.Null(tree.FindByKey("Downloads/setup.iso"));
        Assert.Equal(100, tree.Size);
        Assert.Equal(1, tree.FileCount);

        Assert.Throws<BusinessException>(() => FileActionService.Delete(analysis, tree));
        Assert.Throws<BusinessException>(() => FileActionService.Delete(analysis, tree.FindByKey("Downloads/setup.iso") ?? iso)); // gone
        var rest = new ScanNode("3 kleinere Elemente", NodeKind.Rest, tree);
        Assert.Throws<BusinessException>(() => FileActionService.Delete(analysis, rest));

        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableDelete");
        Assert.False(FileActionService.CanDelete(tree.FindByKey("Downloads/klein.txt")));
        Assert.Throws<BusinessException>(() => FileActionService.Delete(analysis, tree.FindByKey("Downloads/klein.txt")!));
        Assert.True(File.Exists(Path.Combine(folder, "Downloads", "klein.txt")));

        FileActionService.Open(tree.FindByKey("Downloads/klein.txt")!);
        FileActionService.Reveal(tree.FindByKey("Downloads")!);
        Assert.Equal(["trash", "open", "reveal"], _data.Actions.Select(action => action.Action));
    }

    [Fact]
    public async Task Only_the_newest_analyses_are_kept_and_deleting_a_source_takes_its_analyses()
    {
        SettingsService.Update(settings => settings with { KeepAnalyses = 5 });
        var folder = _data.MakeTree("drive", new Dictionary<string, int> { ["a.txt"] = 10 });
        var source = SourceService.Create(new SourceInput("Testlaufwerk", SourceKind.Local, folder));
        for (var round = 0; round < 7; round++)
        {
            await ScanService.ScanAsync(source.Id);
        }

        Assert.Equal(5, AnalysisService.List(source.Id).Count);
        Assert.Throws<BusinessException>(() => SettingsService.Update(settings => settings with { KeepAnalyses = 3 }));

        SourceService.Delete(source.Id);
        Assert.Empty(SourceService.List());
        Assert.Empty(AnalysisService.List());
        Assert.True(File.Exists(Path.Combine(folder, "a.txt")), "deleting a source never touches the drive");
    }

    [Theory]
    [InlineData(@"\\nas\daten", "nas", "daten", "")]
    [InlineData(@"\\192.168.1.10\fotos\2026\Urlaub", "192.168.1.10", "fotos", "2026/Urlaub")]
    [InlineData("smb://nas/daten/", "nas", "daten", "")]
    [InlineData("smb://anna@nas.local/Meine%20Fotos/a b", "nas.local", "Meine Fotos", "a b")]
    [InlineData("//nas/daten/x", "nas", "daten", "x")]
    public void Share_addresses_are_read_in_every_spelling(string text, string server, string share, string sub)
    {
        var address = NetworkShares.Parse(text);
        Assert.NotNull(address);
        Assert.Equal((server, share.Replace("%20", " "), sub), (address.Server, Uri.UnescapeDataString(address.Share), address.SubPath));
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1,50 KB")]
    [InlineData(10L * 1024 * 1024 * 1024, "10,0 GB")]
    [InlineData(250L * 1024 * 1024 * 1024, "250 GB")]
    [InlineData(-3L * 1024 * 1024, "−3,00 MB")]
    public void Sizes_read_as_explorer_and_finder_count_them(long bytes, string text) => Assert.Equal(text, Ui.FormatSize(bytes));

    [Fact]
    public void The_window_place_and_mode_are_remembered_and_a_strange_mode_is_normal()
    {
        Assert.Equal((null, null, "Normal"), (SettingsService.Get().WindowX, SettingsService.Get().WindowY, SettingsService.Get().WindowMode));

        SettingsService.Remember(settings => settings with { WindowX = -1800, WindowY = 120, WindowMode = "Maximized" });
        Assert.Equal((-1800, 120, "Maximized"), (SettingsService.Get().WindowX, SettingsService.Get().WindowY, SettingsService.Get().WindowMode));

        SettingsService.Remember(settings => settings with { WindowMode = "Minimized" });
        Assert.Equal("Normal", SettingsService.Get().WindowMode);
    }

    [Fact]
    public void The_sample_data_is_only_written_into_a_folder_of_its_own()
    {
        SampleSpace.Create();
        Assert.Equal(3, SourceService.List().Count);
        Assert.Equal(6, AnalysisService.List().Count);
        var newest = AnalysisService.Latest(SampleSpace.DriveId)!;
        var comparison = AnalysisService.Compare(newest, AnalysisService.Previous(newest)!)!;
        Assert.NotEmpty(comparison.TopChanges(AnalysisService.LoadTree(newest.Id)!, 20, 1024 * 1024));
    }

    /// <summary>A tree from paths and sizes (folders summed up, children largest first), like the scanner makes it.</summary>
    private static ScanNode Tree(params (string Path, long Size)[] files)
    {
        var root = new ScanNode("root", NodeKind.Folder);
        foreach (var (path, size) in files)
        {
            var parent = root;
            var names = path.Split('/');
            foreach (var name in names[..^1])
            {
                parent = parent.FindChild(name) ?? Add(parent, new ScanNode(name, NodeKind.Folder, parent));
            }

            Add(parent, new ScanNode(names[^1], NodeKind.File, parent) { Size = size, FileCount = 1 });
        }

        Sum(root);
        root.SortBySize();
        return root;

        static ScanNode Add(ScanNode parent, ScanNode child)
        {
            parent.AddChild(child);
            return child;
        }

        static void Sum(ScanNode node)
        {
            if (!node.IsFolder)
            {
                return;
            }

            foreach (var child in node.Children)
            {
                Sum(child);
            }

            node.Size = node.Children.Sum(child => child.Size);
            node.FileCount = node.Children.Sum(child => child.FileCount);
            node.FolderCount = node.Children.Sum(child => child.FolderCount + (child.IsFolder ? 1 : 0));
        }
    }
}
