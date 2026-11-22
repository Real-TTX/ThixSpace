namespace ThixSpace.Core.Models;

/// <summary>
/// One analysis of a source: when, how much, how many, and (stored apart, see <see cref="ScanNode"/>) the tree of what fills it.
/// An analysis never changes after it was made; a new scan is a new analysis, so the changes between two of them can be shown.
/// </summary>
public sealed record Analysis
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public Guid SourceId { get; init; }

    /// <summary>The name of the source at the time of the analysis (the source may be renamed or deleted later).</summary>
    public string SourceName { get; init; } = "";

    /// <summary>The path that was analysed, as the source names it.</summary>
    public string Path { get; init; } = "";

    public DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset FinishedAt { get; init; }

    /// <summary>The bytes of every file (files that live only online count nothing).</summary>
    public long TotalBytes { get; init; }

    public long FileCount { get; init; }

    public long FolderCount { get; init; }

    /// <summary>Folders that could not be read (no permission, gone during the scan).</summary>
    public long SkippedCount { get; init; }

    /// <summary>The size of the drive the path lies on, when it could be read.</summary>
    public long? VolumeTotalBytes { get; init; }

    /// <summary>The free space of that drive at the time of the analysis.</summary>
    public long? VolumeFreeBytes { get; init; }

    /// <summary>The computer that made the analysis.</summary>
    public string DeviceName { get; init; } = "";

    /// <summary>The scan was ended before it was complete: the numbers are what was found until then.</summary>
    public bool IsIncomplete { get; init; }

    public SyncState SyncState { get; init; }

    public TimeSpan Duration => FinishedAt - StartedAt;
}
