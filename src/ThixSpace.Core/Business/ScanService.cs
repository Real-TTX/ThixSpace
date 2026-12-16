using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;

namespace ThixSpace.Core.Business;

/// <summary>A running analysis: its source, what it found so far and the way to stop it.</summary>
public sealed class ScanJob(ScanSource source, bool isAutomatic)
{
    private readonly CancellationTokenSource _cancel = new();

    public Guid SourceId => Source.Id;

    public ScanSource Source { get; } = source;

    public ScanProgress Progress { get; } = new();

    public DateTimeOffset StartedAt { get; } = AppClock.UtcNow;

    /// <summary>Started by the automatic analyses, not by the user.</summary>
    public bool IsAutomatic { get; } = isAutomatic;

    internal CancellationToken Token => _cancel.Token;

    public void Cancel() => _cancel.Cancel();
}

/// <summary>
/// Analysing a source: connect (a share), read every folder (<see cref="DiskScanner"/>), keep the result as a new analysis
/// (<see cref="AnalysisService"/>). One analysis runs at a time; a second one waits for the first.
/// </summary>
public static class ScanService
{
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private static ScanJob? _current;

    /// <summary>A scan started (any thread).</summary>
    public static event EventHandler<ScanJob>? Started;

    /// <summary>A scan ended: the new analysis, or null when it was cancelled or failed (any thread).</summary>
    public static event EventHandler<(ScanJob Job, Analysis? Analysis, string? Error)>? Finished;

    /// <summary>The scan that runs now, or null.</summary>
    public static ScanJob? Current => _current;

    public static bool IsScanning => _current is not null;

    /// <summary>
    /// Analyses a source and returns the new analysis; null when it was cancelled. Throws a <see cref="BusinessException"/> when the
    /// source cannot be analysed on this computer (another computer's drive, a share that is not reachable, a scan running).
    /// </summary>
    public static async Task<Analysis?> ScanAsync(Guid sourceId, bool isAutomatic = false, Action<ScanJob>? onStarted = null)
    {
        var source = SourceService.Get(sourceId) ?? throw new BusinessException(T("Diese Quelle gibt es nicht mehr.", "This source no longer exists."));
        if (!SourceService.CanScanHere(source))
        {
            await SourceService.ResolvePathAsync(source, CancellationToken.None); // throws with the reason
        }

        if (_current is { } running)
        {
            if (!isAutomatic && running.IsAutomatic)
            {
                running.Cancel(); // the user's wish goes first
            }
            else
            {
                throw new BusinessException(F("Gerade wird „{0}“ analysiert. Bitte warte, bis die Analyse fertig ist.", "“{0}” is being analyzed right now. Please wait until the analysis is done.", running.Source.Name));
            }
        }

        await OneAtATime.WaitAsync();
        var job = new ScanJob(source, isAutomatic);
        _current = job;
        try
        {
            Started?.Invoke(null, job);
            onStarted?.Invoke(job);
            var path = await SourceService.ResolvePathAsync(source, job.Token);
            var (volumeTotal, volumeFree) = VolumeOf(path);
            if (volumeTotal is { } total && volumeFree is { } free && IsVolumeRoot(path))
            {
                job.Progress.ExpectedBytes = total - free;
            }

            Log.Info($"Scan started ({source.Kind}{(isAutomatic ? ", automatic" : "")})");
            var parallelism = source.IsShare ? 8 : Math.Clamp(Environment.ProcessorCount, 2, 8);
            var tree = await Task.Run(() => DiskScanner.Scan(path, job.Progress, parallelism, job.Token), job.Token);
            var analysis = new Analysis
            {
                SourceId = source.Id,
                SourceName = source.Name,
                Path = source.Path,
                StartedAt = Truncate(job.StartedAt),
                FinishedAt = Truncate(AppClock.UtcNow),
                TotalBytes = tree.Size,
                FileCount = tree.FileCount,
                FolderCount = tree.FolderCount,
                SkippedCount = job.Progress.Skipped,
                VolumeTotalBytes = volumeTotal,
                VolumeFreeBytes = volumeFree,
                DeviceName = AppInfo.MachineName,
            };
            AnalysisService.Add(analysis, tree);
            Log.Info($"Scan finished: {analysis.FileCount} files, {analysis.FolderCount} folders, {analysis.SkippedCount} skipped, {analysis.Duration.TotalSeconds:0.0} s");
            Finished?.Invoke(null, (job, analysis, null));
            return analysis;
        }
        catch (OperationCanceledException)
        {
            Log.Info("Scan cancelled");
            Finished?.Invoke(null, (job, null, null));
            return null;
        }
        catch (BusinessException exception)
        {
            Finished?.Invoke(null, (job, null, exception.Message));
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Scan failed: {exception.Message}");
            Finished?.Invoke(null, (job, null, exception.Message));
            throw new BusinessException(F("Die Analyse ist fehlgeschlagen: {0}", "The analysis failed: {0}", exception.Message));
        }
        finally
        {
            _current = null;
            OneAtATime.Release();
        }
    }

    /// <summary>Times to the millisecond, as the store keeps them (the analysis in memory and the stored one compare the same).</summary>
    private static DateTimeOffset Truncate(DateTimeOffset value) => DateTimeOffset.FromUnixTimeMilliseconds(value.ToUnixTimeMilliseconds());

    /// <summary>Size and free space of the drive the path lies on (null when the system does not say).</summary>
    internal static (long? Total, long? Free) VolumeOf(string path)
    {
        try
        {
            var root = OperatingSystem.IsWindows() ? Path.GetPathRoot(Path.GetFullPath(path)) : MountPointOf(path);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return (null, null);
            }

            var drive = new DriveInfo(root);
            return drive.IsReady ? (drive.TotalSize, drive.AvailableFreeSpace) : (null, null);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    private static bool IsVolumeRoot(string path)
    {
        var full = Path.GetFullPath(path);
        return OperatingSystem.IsWindows()
            ? string.Equals(Path.GetPathRoot(full)?.TrimEnd('\\'), full.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            : string.Equals(MountPointOf(full), full.TrimEnd('/') is { Length: > 0 } trimmed ? trimmed : "/", StringComparison.Ordinal);
    }

    /// <summary>The mount point a path lies on (macOS, Linux): the longest mounted path that contains it.</summary>
    private static string MountPointOf(string path)
    {
        var full = Path.GetFullPath(path);
        return DriveInfo.GetDrives()
            .Select(drive => drive.RootDirectory.FullName.TrimEnd('/') is { Length: > 0 } root ? root : "/")
            .Where(root => root == "/" || full == root || full.StartsWith(root + "/", StringComparison.Ordinal))
            .OrderByDescending(root => root.Length)
            .FirstOrDefault() ?? "/";
    }
}
