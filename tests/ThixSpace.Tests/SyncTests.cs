using System.Text.Json;
using ThixSpace.Core.Business;
using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;

namespace ThixSpace.Tests;

/// <summary>
/// The sync with MatCloud's general sync against <see cref="FakeCloud"/>: two computers (two data folders and computer names) that keep
/// their sources and analyses the same – new, renamed, deleted – the password of a share that never leaves its computer, and the
/// sign-in with a password and in the browser.
/// </summary>
public sealed class SyncTests : IDisposable
{
    private const string Server = "https://cloud.example.test";

    private readonly TestData _data = new();
    private readonly FakeCloud _cloud = new();
    private readonly Device _anna;
    private readonly Device _laptop;

    public SyncTests()
    {
        CloudClient.HandlerForTests = () => _cloud;
        _anna = new Device(Path.Combine(_data.Folder, "anna-pc"), "ANNA-PC");
        _laptop = new Device(Path.Combine(_data.Folder, "laptop"), "LAPTOP");
    }

    public void Dispose()
    {
        AppInfo.Pin(null);
        _data.Dispose();
    }

    [Fact]
    public async Task Two_computers_share_sources_and_analyses_but_never_a_password()
    {
        _anna.Use();
        var folder = _data.MakeTree("anna-drive", new Dictionary<string, int> { ["Videos/film.mp4"] = 80_000, ["notiz.txt"] = 500 });
        var drive = SourceService.Create(new SourceInput("Annas Laufwerk", SourceKind.Local, folder));
        var nas = SourceService.Create(new SourceInput("NAS", SourceKind.Smb, @"\\nas\daten", "anna", "streng-geheim"));
        var analysis = (await ScanService.ScanAsync(drive.Id))!;
        await _anna.ConnectAsync();
        await _anna.SyncAsync();

        Assert.Equal(2, _cloud.Live("sources").Count);
        Assert.Single(_cloud.Live("analyses"));
        Assert.DoesNotContain(_cloud.Items.Values, item => item.Data?.Contains("streng-geheim", StringComparison.Ordinal) == true);

        await _laptop.ConnectAsync();
        await _laptop.SyncAsync();
        var sources = SourceService.List();
        Assert.Equal(["Annas Laufwerk", "NAS"], sources.Select(source => source.Name).Order());
        var remoteDrive = sources.Single(source => source.Id == drive.Id);
        Assert.Equal("ANNA-PC", remoteDrive.DeviceName);
        Assert.False(SourceService.CanScanHere(remoteDrive), "Anna's drive is analysed on Anna's computer only");
        Assert.True(SourceService.CanScanHere(sources.Single(source => source.Id == nas.Id)), "a share can be analysed anywhere");
        Assert.False(sources.Single(source => source.Id == nas.Id).HasPassword, "the password stays on Anna's computer");
        var copy = Assert.Single(AnalysisService.List());
        Assert.Equal((analysis.Id, 80_500L, "ANNA-PC"), (copy.Id, copy.TotalBytes, copy.DeviceName));
        Assert.Equal(80_000, AnalysisService.LoadTree(copy.Id)!.FindByKey("Videos/film.mp4")!.Size);

        // Renamed on the laptop, deleted analysis on Anna's computer: both arrive on the other side.
        SourceService.Update(nas.Id, new SourceInput("NAS Daten", SourceKind.Smb, @"\\nas\daten", "anna"));
        await _laptop.SyncAsync();
        _anna.Use();
        await _anna.SyncAsync();
        Assert.Equal("NAS Daten", SourceService.Get(nas.Id)!.Name);
        Assert.True(SourceService.Get(nas.Id)!.HasPassword, "a change from elsewhere keeps the password of this computer");
        AnalysisService.Delete(analysis.Id);
        await _anna.SyncAsync();
        Assert.Empty(_cloud.Live("analyses"));

        _laptop.Use();
        await _laptop.SyncAsync();
        Assert.Empty(AnalysisService.List());

        // A source deleted on the laptop goes on Anna's computer too.
        SourceService.Delete(nas.Id);
        await _laptop.SyncAsync();
        _anna.Use();
        await _anna.SyncAsync();
        Assert.Null(SourceService.Get(nas.Id));
        Assert.NotNull(SourceService.Get(drive.Id));
    }

    [Fact]
    public async Task An_analysis_in_the_cloud_is_a_pruned_tree_that_fits_its_limit()
    {
        _anna.Use();
        var files = Enumerable.Range(0, 300).ToDictionary(index => $"f{index / 30}/datei{index}.bin", index => 1000 + index);
        var folder = _data.MakeTree("viele", files);
        var source = SourceService.Create(new SourceInput("Viele", SourceKind.Local, folder));
        await ScanService.ScanAsync(source.Id);
        await _anna.ConnectAsync();
        await _anna.SyncAsync();

        var item = Assert.Single(_cloud.Live("analyses"));
        Assert.True(item.Data!.Length < MatCloud.Contract.SyncContract.MaxDataLength);
        using var json = JsonDocument.Parse(item.Data);
        Assert.Equal(300, json.RootElement.GetProperty("fileCount").GetInt64());
        Assert.True(json.RootElement.TryGetProperty("tree", out _));
    }

    [Fact]
    public async Task Signing_in_in_the_browser_waits_for_the_code_to_be_confirmed()
    {
        _anna.Use();
        var codes = new List<string>();
        var opened = new List<string>();
        var task = SyncService.ConnectInBrowserAsync(Server, "ANNA-PC", start => codes.Add(start.Code), opened.Add);
        while (codes.Count == 0)
        {
            await Task.Delay(10);
        }

        _cloud.Approve(codes[0]);
        Assert.True(await task);
        Assert.True(SettingsService.Get().Cloud.IsConnected);
        Assert.Single(opened);
        await SyncService.DisconnectAsync();
        Assert.False(SettingsService.Get().Cloud.IsConnected);
    }

    [Fact]
    public async Task A_wrong_password_shows_at_its_field()
    {
        _anna.Use();
        var error = await Assert.ThrowsAsync<BusinessException>(() => SyncService.ConnectAsync(Server, FakeCloud.UserName, "falsch", "ANNA-PC"));
        Assert.Equal("Password", error.Field);
        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableCloud");
        await Assert.ThrowsAsync<BusinessException>(() => SyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "ANNA-PC"));
    }

    /// <summary>One computer: its own data folder and name. <see cref="Use"/> switches the process over to it.</summary>
    private sealed class Device(string folder, string name)
    {
        public void Use()
        {
            SyncService.Stop();
            SpaceStore.Close();
            AppPaths.UseDirectoryForTests(folder);
            Directory.CreateDirectory(folder);
            SettingsStore.Reset();
            SourceService.ResetForTests();
            AnalysisService.ResetForTests();
            AppInfo.Pin("1.0.0", "release", 1, name);
        }

        public async Task ConnectAsync()
        {
            Use();
            await SyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, name);
            SyncService.Stop(); // the tests sync step by step
        }

        public async Task SyncAsync()
        {
            Use();
            await SyncService.SyncOnceAsync();
            SourceService.ResetForTests();
            AnalysisService.ResetForTests();
        }
    }
}
