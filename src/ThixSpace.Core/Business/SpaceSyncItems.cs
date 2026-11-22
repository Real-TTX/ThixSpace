using System.Text.Json;
using MatCloud.Contract;
using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;

namespace ThixSpace.Core.Business;

/// <summary>
/// ThixSpace's items in the general sync of MatCloud (app "space"): collection "sources" (key = the GUID of the source, data = JSON of
/// name, kind, path, user name, computer; never the password) and collection "analyses" (key = the GUID of the analysis, data = JSON of
/// the numbers and the tree, pruned to the largest <see cref="AnalysisService.SyncedNodes"/> nodes, Brotli + Base64). An analysis never
/// changes; deleting either is a tombstone. The last writer wins by UpdatedAt (MatCloud's rule).
/// </summary>
internal static class SpaceSyncItems
{
    public const string Sources = "sources";
    public const string Analyses = "analyses";
    public const string SourceRow = "source";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The item for a pending row (null when the row is gone meanwhile or too large for the cloud).</summary>
    public static SyncItemDto? ToItem(PendingRow row)
    {
        var collection = row.Kind == SourceRow ? Sources : Analyses;
        if (row.IsDeleted)
        {
            return new SyncItemDto { Collection = collection, Key = row.Id.ToString("D"), UpdatedAt = row.ClientUpdateDate, IsDeleted = true };
        }

        string? data = row.Kind == SourceRow ? SourceData(row.Id) : AnalysisData(row.Id);
        return data is null ? null : new SyncItemDto { Collection = collection, Key = row.Id.ToString("D"), Data = data, UpdatedAt = row.ClientUpdateDate };
    }

    /// <summary>Applies an item of the cloud here (when it is newer than what this computer has).</summary>
    public static void Apply(SyncItemDto item)
    {
        if (!Guid.TryParse(item.Key, out var id))
        {
            return;
        }

        try
        {
            switch (item.Collection)
            {
                case Sources:
                    ApplySource(id, item);
                    break;
                case Analyses:
                    ApplyAnalysis(id, item);
                    break;
            }
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidDataException or EndOfStreamException)
        {
            Log.Warning($"Sync: item {item.Collection}/{item.Key} could not be read ({exception.GetType().Name})");
        }
    }

    private static void ApplySource(Guid id, SyncItemDto item)
    {
        var local = SpaceStore.ClientUpdateDate("Source", id);
        if (local is { } known && known >= item.UpdatedAt)
        {
            return;
        }

        if (item.IsDeleted || item.Data is null)
        {
            if (local is not null)
            {
                SourceService.ApplyRemoteDelete(id);
            }

            return;
        }

        var data = JsonSerializer.Deserialize<SourceDto>(item.Data, Json) ?? throw new JsonException("empty");
        var existing = SpaceStore.FindSource(id, out _);
        SourceService.ApplyRemote(new ScanSource
        {
            Id = id,
            Name = data.Name,
            Kind = Enum.IsDefined(data.Kind) ? data.Kind : Models.SourceKind.Local,
            Path = data.Path,
            UserName = data.UserName ?? "",
            DeviceName = data.DeviceName ?? "",
            CreateDate = existing?.CreateDate ?? data.CreateDate ?? item.UpdatedAt,
            UpdateDate = item.UpdatedAt,
        });
    }

    private static void ApplyAnalysis(Guid id, SyncItemDto item)
    {
        var exists = SpaceStore.AnalysisExists(id, out var isDeleted);
        if (item.IsDeleted || item.Data is null)
        {
            if (exists && !isDeleted)
            {
                AnalysisService.ApplyRemoteDelete(id);
            }

            return;
        }

        if (exists)
        {
            return; // an analysis never changes; a local tombstone wins until it is pushed
        }

        var data = JsonSerializer.Deserialize<AnalysisDto>(item.Data, Json) ?? throw new JsonException("empty");
        var tree = TreeCodec.DecodeText(data.Tree);
        AnalysisService.ApplyRemote(new Analysis
        {
            Id = id,
            SourceId = data.SourceId,
            SourceName = data.SourceName,
            Path = data.Path,
            StartedAt = data.StartedAt,
            FinishedAt = data.FinishedAt,
            TotalBytes = data.TotalBytes,
            FileCount = data.FileCount,
            FolderCount = data.FolderCount,
            SkippedCount = data.SkippedCount,
            VolumeTotalBytes = data.VolumeTotalBytes,
            VolumeFreeBytes = data.VolumeFreeBytes,
            DeviceName = data.DeviceName,
            IsIncomplete = data.IsIncomplete,
        }, tree, item.UpdatedAt);
    }

    private static string? SourceData(Guid id)
    {
        var source = SpaceStore.FindSource(id, out var isDeleted);
        if (source is null || isDeleted)
        {
            return null;
        }

        return JsonSerializer.Serialize(new SourceDto(source.Name, source.Kind, source.Path, source.UserName, source.DeviceName, source.CreateDate), Json);
    }

    /// <summary>The analysis with its tree; the tree is pruned further until the item fits into the cloud's limit.</summary>
    private static string? AnalysisData(Guid id)
    {
        var analysis = AnalysisService.Get(id);
        var tree = analysis is null ? null : AnalysisService.LoadTree(id);
        if (analysis is null || tree is null)
        {
            return null;
        }

        for (var nodes = AnalysisService.SyncedNodes; nodes >= 500; nodes /= 2)
        {
            var dto = new AnalysisDto(analysis.SourceId, analysis.SourceName, analysis.Path, analysis.StartedAt, analysis.FinishedAt, analysis.TotalBytes,
                analysis.FileCount, analysis.FolderCount, analysis.SkippedCount, analysis.VolumeTotalBytes, analysis.VolumeFreeBytes, analysis.DeviceName,
                analysis.IsIncomplete, TreeCodec.EncodeText(TreeTools.Prune(tree, nodes)));
            var json = JsonSerializer.Serialize(dto, Json);
            if (json.Length <= SyncContract.MaxDataLength)
            {
                return json;
            }
        }

        return null;
    }

    private sealed record SourceDto(string Name, Models.SourceKind Kind, string Path, string? UserName, string? DeviceName, DateTimeOffset? CreateDate);

    private sealed record AnalysisDto(Guid SourceId, string SourceName, string Path, DateTimeOffset StartedAt, DateTimeOffset FinishedAt, long TotalBytes,
        long FileCount, long FolderCount, long SkippedCount, long? VolumeTotalBytes, long? VolumeFreeBytes, string DeviceName, bool IsIncomplete, string Tree);
}
