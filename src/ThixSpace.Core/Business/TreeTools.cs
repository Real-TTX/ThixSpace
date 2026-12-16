using ThixSpace.Core.Models;

namespace ThixSpace.Core.Business;

/// <summary>
/// Pure functions on trees: a smaller copy that keeps the large things (stored and synced trees), searching, the largest files.
/// </summary>
public static class TreeTools
{
    /// <summary>
    /// A copy with at most about <paramref name="maxNodes"/> nodes: the largest ones stay (a folder is never smaller than what is inside,
    /// so the folders above a kept node stay too), the rest of each folder becomes one <see cref="NodeKind.Rest"/> node with its sum.
    /// </summary>
    public static ScanNode Prune(ScanNode root, int maxNodes)
    {
        var threshold = SizeThreshold(root, maxNodes);
        return CopyAbove(root, null, threshold);
    }

    /// <summary>Every node below <paramref name="root"/> whose name contains <paramref name="text"/> (largest first, at most <paramref name="limit"/>).</summary>
    public static List<ScanNode> Search(ScanNode root, string text, FileCategory? category, int limit)
    {
        var found = new List<ScanNode>();
        foreach (var node in root.DescendantsAndSelf())
        {
            if (node.IsRoot || node.Kind == NodeKind.Rest)
            {
                continue;
            }

            if (category is { } wanted && (!node.IsFile || FileCategories.Of(node) != wanted))
            {
                continue;
            }

            if (text.Length == 0 || node.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                found.Add(node);
            }
        }

        return found.OrderByDescending(node => node.Size).Take(limit).ToList();
    }

    /// <summary>The largest files below <paramref name="root"/> (of one kind, if given).</summary>
    public static List<ScanNode> LargestFiles(ScanNode root, FileCategory? category, int limit)
    {
        var heap = new PriorityQueue<ScanNode, long>();
        foreach (var node in root.DescendantsAndSelf())
        {
            if (!node.IsFile || (category is { } wanted && FileCategories.Of(node) != wanted))
            {
                continue;
            }

            heap.Enqueue(node, node.Size);
            if (heap.Count > limit)
            {
                heap.Dequeue();
            }
        }

        var files = new List<ScanNode>(heap.Count);
        while (heap.Count > 0)
        {
            files.Add(heap.Dequeue());
        }

        files.Reverse();
        return files;
    }

    /// <summary>Bytes and files per kind below <paramref name="root"/> (largest kind first).</summary>
    public static List<CategoryTotal> Totals(ScanNode root)
    {
        var bytes = new long[FileCategories.Palette.Count];
        var counts = new long[FileCategories.Palette.Count];
        foreach (var node in root.DescendantsAndSelf())
        {
            if (node.IsFile)
            {
                var index = (int)FileCategories.Of(node);
                bytes[index] += node.Size;
                counts[index]++;
            }
            else if (node.Kind == NodeKind.Rest)
            {
                bytes[(int)FileCategory.Other] += node.Size;
                counts[(int)FileCategory.Other] += node.FileCount;
            }
        }

        return FileCategories.Palette
            .Select(info => new CategoryTotal(info, bytes[(int)info.Category], counts[(int)info.Category]))
            .Where(total => total.Files > 0)
            .OrderByDescending(total => total.Bytes)
            .ToList();
    }

    private static long SizeThreshold(ScanNode root, int maxNodes)
    {
        var sizes = new List<long>();
        foreach (var node in root.DescendantsAndSelf())
        {
            sizes.Add(node.Size);
        }

        if (sizes.Count <= maxNodes)
        {
            return long.MinValue;
        }

        sizes.Sort();
        return sizes[sizes.Count - maxNodes];
    }

    private static ScanNode CopyAbove(ScanNode source, ScanNode? parent, long threshold)
    {
        var copy = new ScanNode(source.Name, source.Kind, parent)
        {
            Size = source.Size,
            FileCount = source.FileCount,
            FolderCount = source.FolderCount,
            LastWriteUtc = source.LastWriteUtc,
        };
        long restSize = 0, restFiles = 0, restItems = 0;
        foreach (var child in source.Children)
        {
            if (child.Size >= threshold && child.Kind != NodeKind.Rest)
            {
                copy.AddChild(CopyAbove(child, copy, threshold));
            }
            else
            {
                restSize += child.Size;
                restFiles += child.FileCount;
                restItems += child.Kind == NodeKind.Rest ? Math.Max(1, child.FileCount) : 1;
            }
        }

        if (restItems > 0)
        {
            // the name is data (stored and synced, always German); a person reads ScanNode.DisplayName
            copy.AddChild(new ScanNode(restItems == 1 ? "1 kleineres Element" : $"{restItems} kleinere Elemente", NodeKind.Rest, copy)
            {
                Size = restSize,
                FileCount = restFiles,
            });
            copy.ChildList!.Sort(static (a, b) => b.Size.CompareTo(a.Size));
        }

        return copy;
    }
}

/// <summary>The bytes and the number of files of one kind.</summary>
public sealed record CategoryTotal(FileCategoryInfo Category, long Bytes, long Files);
