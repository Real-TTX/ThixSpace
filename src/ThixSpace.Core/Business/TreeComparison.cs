using ThixSpace.Core.Models;

namespace ThixSpace.Core.Business;

public enum ChangeKind
{
    /// <summary>Not known: the earlier analysis kept it only in a sum of small things.</summary>
    Unknown = 0,
    Same = 1,
    Grown = 2,
    Shrunk = 3,

    /// <summary>Not there in the earlier analysis.</summary>
    New = 4,

    /// <summary>There in the earlier analysis, gone now.</summary>
    Removed = 5,
}

/// <summary>How one file or folder changed between two analyses.</summary>
public readonly record struct NodeChange(ChangeKind Kind, long Delta)
{
    public static readonly NodeChange Unknown = new(ChangeKind.Unknown, 0);

    public bool IsKnown => Kind != ChangeKind.Unknown;
}

/// <summary>One line of "Was hat sich verändert": the path below the root, how and by how much.</summary>
public sealed record ChangeEntry(string Key, string Name, bool IsFolder, ChangeKind Kind, long Delta, long Size, ScanNode? Node);

/// <summary>
/// The difference between the tree shown now and an earlier analysis of the same source: per file or folder (by its path below
/// the root) what it was then. Trees that are kept are pruned (<see cref="TreeTools.Prune"/>), so a small thing of the earlier
/// analysis may be hidden in a sum: then its change is <see cref="ChangeKind.Unknown"/>, never guessed.
/// </summary>
public sealed class TreeComparison
{
    private readonly Dictionary<string, PreviousNode> _previous;

    public TreeComparison(Analysis previous, ScanNode previousRoot)
    {
        Previous = previous;
        _previous = new Dictionary<string, PreviousNode>(ScanNode.PathComparer);
        var stack = new Stack<(ScanNode Node, string Key)>();
        stack.Push((previousRoot, ""));
        while (stack.Count > 0)
        {
            var (node, key) = stack.Pop();
            var hasRest = node.Children.Any(child => child.Kind == NodeKind.Rest);
            _previous[key] = new PreviousNode(node.Name, node.Size, node.IsFolder, hasRest);
            foreach (var child in node.Children)
            {
                if (child.Kind != NodeKind.Rest)
                {
                    stack.Push((child, key.Length == 0 ? child.Name : key + "/" + child.Name));
                }
            }
        }

        PreviousTotal = previousRoot.Size;
    }

    /// <summary>The analysis compared with.</summary>
    public Analysis Previous { get; }

    public long PreviousTotal { get; }

    public NodeChange ChangeOf(ScanNode node) => node.Kind == NodeKind.Rest ? NodeChange.Unknown : ChangeOf(node.RelativeKey, node.Size);

    /// <summary>The change of the thing at <paramref name="key"/> (path below the root) that has <paramref name="size"/> bytes now.</summary>
    public NodeChange ChangeOf(string key, long size)
    {
        if (_previous.TryGetValue(key, out var before))
        {
            var delta = size - before.Size;
            return new NodeChange(delta > 0 ? ChangeKind.Grown : delta < 0 ? ChangeKind.Shrunk : ChangeKind.Same, delta);
        }

        // Not there before: new - unless the folder above it kept small things only as a sum (then it may have been there).
        var slash = key.LastIndexOf('/');
        var parentKey = slash < 0 ? "" : key[..slash];
        if (_previous.TryGetValue(parentKey, out var parent))
        {
            return parent.HasRest ? NodeChange.Unknown : new NodeChange(ChangeKind.New, size);
        }

        // The folder above is new as well (or unknown): ask it.
        return parentKey.Length == 0 ? NodeChange.Unknown : ChangeOf(parentKey, 0).Kind == ChangeKind.New ? new NodeChange(ChangeKind.New, size) : NodeChange.Unknown;
    }

    /// <summary>
    /// What changed most below <paramref name="root"/>: the most specific folders and files whose change matters (at least
    /// <paramref name="minimumBytes"/>), a folder only when its change is not mostly one of its children; removed things too.
    /// </summary>
    public List<ChangeEntry> TopChanges(ScanNode root, int count, long minimumBytes)
    {
        var significant = new Dictionary<string, ChangeEntry>(ScanNode.PathComparer);
        var currentKeys = new HashSet<string>(ScanNode.PathComparer);
        var stack = new Stack<(ScanNode Node, string Key)>();
        stack.Push((root, root.RelativeKey));
        while (stack.Count > 0)
        {
            var (node, key) = stack.Pop();
            currentKeys.Add(key);
            if (!node.IsRoot && node.Kind != NodeKind.Rest)
            {
                var change = ChangeOf(key, node.Size);
                if (change.Kind is ChangeKind.Grown or ChangeKind.Shrunk or ChangeKind.New && Math.Abs(change.Delta) >= minimumBytes)
                {
                    significant[key] = new ChangeEntry(key, node.Name, node.IsFolder, change.Kind, change.Delta, node.Size, node);
                }
            }

            foreach (var child in node.Children)
            {
                if (child.Kind != NodeKind.Rest)
                {
                    stack.Push((child, key.Length == 0 ? child.Name : key + "/" + child.Name));
                }
            }
        }

        // Gone since then: a thing of the earlier analysis whose folder is still there (the folder itself is not gone).
        var rootKey = root.RelativeKey;
        foreach (var (key, before) in _previous)
        {
            if (key.Length == 0 || currentKeys.Contains(key) || before.Size < minimumBytes || !IsBelow(key, rootKey))
            {
                continue;
            }

            var slash = key.LastIndexOf('/');
            var parentKey = slash < 0 ? "" : key[..slash];
            if (currentKeys.Contains(parentKey))
            {
                significant[key] = new ChangeEntry(key, before.Name, before.IsFolder, ChangeKind.Removed, -before.Size, 0, null);
            }
        }

        // A folder whose change is mostly one child's says less than that child.
        var explained = new HashSet<string>(ScanNode.PathComparer);
        foreach (var (key, entry) in significant)
        {
            var slash = key.LastIndexOf('/');
            if (slash < 0)
            {
                continue;
            }

            var parentKey = key[..slash];
            if (significant.TryGetValue(parentKey, out var parent) && Math.Sign(parent.Delta) == Math.Sign(entry.Delta)
                && Math.Abs(entry.Delta) >= Math.Abs(parent.Delta) * 0.8)
            {
                explained.Add(parentKey);
            }
        }

        return significant.Values
            .Where(entry => !explained.Contains(entry.Key))
            .OrderByDescending(entry => Math.Abs(entry.Delta))
            .Take(count)
            .ToList();
    }

    private static bool IsBelow(string key, string rootKey) =>
        rootKey.Length == 0 || key.StartsWith(rootKey + "/", ScanNode.PathComparison);

    private readonly record struct PreviousNode(string Name, long Size, bool IsFolder, bool HasRest);
}
