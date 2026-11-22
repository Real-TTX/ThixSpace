using System.IO.Enumeration;
using ThixSpace.Core.Models;

namespace ThixSpace.Core.Infrastructure;

/// <summary>What a running scan has found so far (read by the UI a few times a second; written by many threads).</summary>
public sealed class ScanProgress
{
    private long _files;
    private long _folders;
    private long _bytes;
    private long _skipped;

    public long Files => Interlocked.Read(ref _files);

    public long Folders => Interlocked.Read(ref _folders);

    public long Bytes => Interlocked.Read(ref _bytes);

    public long Skipped => Interlocked.Read(ref _skipped);

    /// <summary>The folder read right now.</summary>
    public string CurrentPath { get; internal set; } = "";

    /// <summary>The bytes the drive holds in all (to show how far a scan of a whole drive is), when known.</summary>
    public long? ExpectedBytes { get; internal set; }

    internal void AddFile(long bytes)
    {
        Interlocked.Increment(ref _files);
        Interlocked.Add(ref _bytes, bytes);
    }

    internal void AddFolder() => Interlocked.Increment(ref _folders);

    internal void AddSkipped() => Interlocked.Increment(ref _skipped);
}

/// <summary>
/// Reads a folder with everything below it into a <see cref="ScanNode"/> tree, fast: the entries come straight from the file
/// system (<see cref="FileSystemEnumerable{TResult}"/>, no FileInfo per file) and the first levels are read in parallel
/// (a share in the network profits most). Links and junctions are not followed (nothing is counted twice, no loops);
/// files that live only online (OneDrive, iCloud placeholders) count nothing, they take no room on the drive. Folders
/// that cannot be read are counted as skipped. The infrastructure reads; <see cref="Business.ScanService"/> decides.
/// </summary>
internal static class DiskScanner
{
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private const int ParallelDepth = 3;

    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        AttributesToSkip = 0,
    };

    /// <summary>Folders of the macOS and Linux root that are other volumes or no files at all (counted twice or endless otherwise).</summary>
    private static readonly HashSet<string> SkippedUnixRoots = ["/System/Volumes", "/Volumes", "/dev", "/proc", "/sys", "/Network", "/private/var/vm", "/run"];

    /// <summary>Reads <paramref name="path"/>; the root of the tree is named by the full path.</summary>
    public static ScanNode Scan(string path, ScanProgress progress, int parallelism, CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(path);
        var root = new ScanNode(fullPath, NodeKind.Folder);
        var info = new DirectoryInfo(fullPath);
        root.LastWriteUtc = info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue;
        ScanFolder(root, fullPath, 0, progress, Math.Max(1, parallelism), cancellationToken);
        root.SortBySize();
        return root;
    }

    private static void ScanFolder(ScanNode folder, string path, int depth, ScanProgress progress, int parallelism, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        progress.CurrentPath = path;
        var subfolders = new List<(ScanNode Node, string Path)>();
        try
        {
            var entries = new FileSystemEnumerable<Entry>(path, static (ref FileSystemEntry entry) => new Entry(
                entry.FileName.ToString(), entry.IsDirectory, entry.Length, entry.Attributes, entry.LastWriteTimeUtc.UtcDateTime), Options);
            foreach (var entry in entries)
            {
                if (entry.IsDirectory)
                {
                    var child = new ScanNode(entry.Name, NodeKind.Folder, folder) { LastWriteUtc = entry.LastWriteUtc };
                    folder.AddChild(child);
                    progress.AddFolder();
                    var childPath = Path.Join(path, entry.Name);
                    if ((entry.Attributes & FileAttributes.ReparsePoint) == 0 && !IsSkippedUnixRoot(childPath))
                    {
                        subfolders.Add((child, childPath));
                    }

                    continue;
                }

                var onlineOnly = (entry.Attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0;
                var fileSize = onlineOnly ? 0 : entry.Length;
                folder.AddChild(new ScanNode(entry.Name, NodeKind.File, folder) { Size = fileSize, FileCount = 1, LastWriteUtc = entry.LastWriteUtc });
                progress.AddFile(fileSize);
            }
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            progress.AddSkipped();
        }

        if (depth < ParallelDepth && subfolders.Count > 1 && parallelism > 1)
        {
            Parallel.ForEach(subfolders, new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = cancellationToken },
                sub => ScanFolder(sub.Node, sub.Path, depth + 1, progress, parallelism, cancellationToken));
        }
        else
        {
            foreach (var sub in subfolders)
            {
                ScanFolder(sub.Node, sub.Path, depth + 1, progress, parallelism, cancellationToken);
            }
        }

        long size = 0, files = 0, folders = 0;
        foreach (var child in folder.Children)
        {
            size += child.Size;
            files += child.FileCount;
            folders += child.FolderCount + (child.IsFolder ? 1 : 0);
        }

        folder.Size = size;
        folder.FileCount = files;
        folder.FolderCount = folders;
    }

    private static bool IsSkippedUnixRoot(string path) => !OperatingSystem.IsWindows() && SkippedUnixRoots.Contains(path);

    private readonly record struct Entry(string Name, bool IsDirectory, long Length, FileAttributes Attributes, DateTime LastWriteUtc);
}
