using MatCloud.Contract;
using ThixSpace.Core.Business;
using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Platform;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ThixSpace.Tests;

/// <summary>
/// Every test gets its own data folder, no sources, a token store in memory and no machine policies. Nothing a test does touches
/// the real sources, analyses, settings, Keychain or registry, no file is opened, shown or moved to the trash by the system
/// (<see cref="FileSystemActions.ForTests"/>), and no address or folder opens (<see cref="Ui.OpenExternalForTests"/>).
/// </summary>
internal sealed class TestData : IDisposable
{
    public TestData()
    {
        UiTestApp.BeginTest();
        Folder = Path.Combine(Path.GetTempPath(), "thixspace-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        SpaceStore.Close();
        AppPaths.UseDirectoryForTests(Folder);
        SettingsStore.Reset();
        TokenStore.UseMemoryForTests(true);
        CloudHandoff.Folder = Path.Combine(Folder, "handoff"); // never the sign-in a real MatLauncher left
        AccessPolicy.UsePolicyReaderForTests(_ => false);
        CloudClient.HandlerForTests = null;
        Ui.OpenExternalForTests = _ => { }; // never a real browser or folder
        FileSystemActions.ForTests = (action, path) => Actions.Add((action, path));
        SyncService.ResetForTests();
        AnalysisService.ResetForTests();
        SourceService.ResetForTests();
    }

    public string Folder { get; }

    /// <summary>What the system would have done (open, reveal, trash, delete) with which path.</summary>
    public List<(string Action, string Path)> Actions { get; } = [];

    /// <summary>A folder with files for a scan: <c>name → bytes</c> with '/' in the names.</summary>
    public string MakeTree(string name, IReadOnlyDictionary<string, int> files)
    {
        var root = Path.Combine(Folder, name);
        Directory.CreateDirectory(root);
        foreach (var (file, bytes) in files)
        {
            var path = Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[bytes]);
        }

        return root;
    }

    public void Dispose()
    {
        try
        {
            UiTestApp.CloseWindows();
        }
        finally
        {
            Restore();
        }
    }

    private void Restore()
    {
        SyncService.Stop();
        SpaceStore.Close();
        CloudClient.HandlerForTests = null;
        Ui.OpenExternalForTests = null;
        FileSystemActions.ForTests = null;
        AccessPolicy.UsePolicyReaderForTests(null);
        TokenStore.UseMemoryForTests(false);
        CloudHandoff.Folder = CloudHandoff.DefaultFolder();
        AnalysisService.ResetForTests();
        SettingsStore.Reset();
        AppPaths.UseDirectoryForTests(null);
        SourceService.ResetForTests();
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>The main window in a test.</summary>
internal static class TestWindows
{
    /// <summary>
    /// Closing the window with "Anwendung ins Tray minimieren" off (the default) asks App to end ThixSpace; a test has no App to end, so the
    /// window only leaves the screen – as closing it always did. No window of an earlier test stays shown and remembers its place into a later one.
    /// </summary>
    public static MainWindow HiddenOnExit(this MainWindow window)
    {
        window.ExitRequested += (_, _) => window.Hide();
        return window;
    }
}
