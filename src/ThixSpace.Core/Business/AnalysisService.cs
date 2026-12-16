using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;

namespace ThixSpace.Core.Business;

/// <summary>
/// The analyses: the list, the tree of each, the earlier analysis of the same source and what changed since then, deleting.
/// The tree of an analysis made on this computer is kept whole in memory while ThixSpace runs (every file can be opened and
/// deleted); on disk it keeps the largest <see cref="StoredNodes"/> nodes, in the cloud the largest <see cref="SyncedNodes"/>.
/// </summary>
public static class AnalysisService
{
    /// <summary>The most nodes the tree of an analysis keeps on disk.</summary>
    public const int StoredNodes = 300_000;

    /// <summary>The most nodes the tree of an analysis has in the cloud (fewer when it would not fit).</summary>
    public const int SyncedNodes = 20_000;

    private static readonly object Gate = new();
    private static readonly Dictionary<Guid, ScanNode> LiveTrees = [];
    private static readonly LinkedList<(Guid Id, ScanNode Tree)> RecentTrees = new();
    private static List<Analysis>? _cache;

    /// <summary>Raised after every change of the list (here or from the cloud), on any thread.</summary>
    public static event EventHandler? Changed;

    /// <summary>Raised when a file or folder was deleted out of a tree (the map draws it again).</summary>
    public static event EventHandler<Guid>? TreeChanged;

    /// <summary>Every analysis, newest first; of one source when <paramref name="sourceId"/> is given.</summary>
    public static IReadOnlyList<Analysis> List(Guid? sourceId = null)
    {
        List<Analysis> all;
        lock (Gate)
        {
            all = _cache ??= SpaceStore.LoadAnalyses();
        }

        return sourceId is { } id ? all.Where(analysis => analysis.SourceId == id).ToList() : all;
    }

    public static Analysis? Get(Guid id) => List().FirstOrDefault(analysis => analysis.Id == id);

    /// <summary>The newest analysis of a source, or null.</summary>
    public static Analysis? Latest(Guid sourceId) => List(sourceId).FirstOrDefault();

    /// <summary>The analysis of the same source made before <paramref name="analysis"/>, or null.</summary>
    public static Analysis? Previous(Analysis analysis) =>
        List(analysis.SourceId).Where(other => other.Id != analysis.Id && other.StartedAt < analysis.StartedAt).MaxBy(other => other.StartedAt);

    /// <summary>The tree of an analysis (whole when it was made here while ThixSpace runs); null when it is not there.</summary>
    public static ScanNode? LoadTree(Guid id)
    {
        lock (Gate)
        {
            if (LiveTrees.TryGetValue(id, out var live))
            {
                return live;
            }

            foreach (var (recentId, tree) in RecentTrees)
            {
                if (recentId == id)
                {
                    return tree;
                }
            }
        }

        var bytes = SpaceStore.ReadTree(id);
        if (bytes is null)
        {
            return null;
        }

        ScanNode decoded;
        try
        {
            decoded = TreeCodec.Decode(bytes);
        }
        catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException or IOException)
        {
            Log.Warning($"The tree of analysis {id} could not be read: {exception.Message}");
            return null;
        }

        lock (Gate)
        {
            RecentTrees.AddFirst((id, decoded));
            while (RecentTrees.Count > 4)
            {
                RecentTrees.RemoveLast();
            }
        }

        return decoded;
    }

    /// <summary>True while the whole tree of the analysis is in memory (made on this computer since ThixSpace started).</summary>
    public static bool IsComplete(Guid id)
    {
        lock (Gate)
        {
            return LiveTrees.ContainsKey(id);
        }
    }

    /// <summary>What changed between <paramref name="analysis"/> and <paramref name="earlier"/> (same source); null when the earlier tree is not there.</summary>
    public static TreeComparison? Compare(Analysis analysis, Analysis earlier)
    {
        if (earlier.SourceId != analysis.SourceId)
        {
            throw new BusinessException(T("Nur Analysen derselben Quelle lassen sich vergleichen.", "Only analyses of the same source can be compared."));
        }

        return LoadTree(earlier.Id) is { } tree ? new TreeComparison(earlier, tree) : null;
    }

    /// <summary>Deletes an analysis (on every device of the cloud account). The one being made cannot be deleted.</summary>
    public static void Delete(Guid id)
    {
        if (Get(id) is null)
        {
            throw new BusinessException(T("Diese Analyse gibt es nicht mehr.", "This analysis no longer exists."));
        }

        DeleteSilently(id, SettingsService.Get().Cloud.IsConnected);
        Refresh();
        SyncService.Kick();
    }

    /// <summary>Keeps the newest <see cref="AppSettings.KeepAnalyses"/> per source; older ones go (here and in the cloud).</summary>
    public static void ApplyKeepRule()
    {
        var keep = SettingsService.Get().KeepAnalyses;
        if (keep <= 0)
        {
            return;
        }

        var connected = SettingsService.Get().Cloud.IsConnected;
        var removed = 0;
        foreach (var group in List().GroupBy(analysis => analysis.SourceId))
        {
            foreach (var old in group.OrderByDescending(analysis => analysis.StartedAt).Skip(keep))
            {
                DeleteSilently(old.Id, connected);
                removed++;
            }
        }

        if (removed > 0)
        {
            Log.Info($"{removed} old analyses removed (keep {keep} per source)");
            Refresh();
            SyncService.Kick();
        }
    }

    /// <summary>A new analysis of this computer: kept (pruned on disk), its whole tree in memory, the older ones by the keep rule.</summary>
    internal static void Add(Analysis analysis, ScanNode tree)
    {
        var connected = SettingsService.Get().Cloud.IsConnected;
        var stored = analysis with { SyncState = connected ? SyncState.Pending : SyncState.Synced };
        SpaceStore.InsertAnalysis(stored, TreeCodec.Encode(TreeTools.Prune(tree, StoredNodes)), analysis.FinishedAt);
        lock (Gate)
        {
            // the whole trees of the newest analysis per source only (they can be large)
            foreach (var other in List(analysis.SourceId))
            {
                LiveTrees.Remove(other.Id);
            }

            LiveTrees[analysis.Id] = tree;
        }

        Refresh();
        ApplyKeepRule();
        SyncService.Kick();
    }

    /// <summary>A file or folder was deleted out of the tree of an analysis.</summary>
    internal static void OnTreeChanged(Guid analysisId) => TreeChanged?.Invoke(null, analysisId);

    /// <summary>The cloud brought an analysis of another device (or this one, after a new sign-in).</summary>
    internal static void ApplyRemote(Analysis analysis, ScanNode tree, DateTimeOffset updatedAt)
    {
        if (SpaceStore.AnalysisExists(analysis.Id, out _))
        {
            return; // an analysis never changes
        }

        SpaceStore.InsertAnalysis(analysis with { SyncState = SyncState.Synced }, TreeCodec.Encode(tree), updatedAt);
        Refresh();
    }

    internal static void ApplyRemoteDelete(Guid id)
    {
        Forget(id);
        SpaceStore.DeleteAnalysis(id, AppClock.UtcNow, keepTombstone: false);
        Refresh();
    }

    internal static void DeleteSilently(Guid id, bool keepTombstone)
    {
        Forget(id);
        SpaceStore.DeleteAnalysis(id, AppClock.UtcNow, keepTombstone);
    }

    internal static void Refresh()
    {
        lock (Gate)
        {
            _cache = null;
        }

        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Tests and the snapshots start without trees in memory.</summary>
    internal static void ResetForTests()
    {
        lock (Gate)
        {
            LiveTrees.Clear();
            RecentTrees.Clear();
            _cache = null;
        }
    }

    private static void Forget(Guid id)
    {
        lock (Gate)
        {
            LiveTrees.Remove(id);
            var node = RecentTrees.First;
            while (node is not null)
            {
                var next = node.Next;
                if (node.Value.Id == id)
                {
                    RecentTrees.Remove(node);
                }

                node = next;
            }
        }
    }
}
