namespace ThixSpace.Core.Models;

public enum NodeKind : byte
{
    Folder = 0,
    File = 1,

    /// <summary>Many small things of a folder taken together (a stored or synced tree keeps only the larger ones).</summary>
    Rest = 2,
}

/// <summary>
/// One file or folder of an analysis. The scanner builds the tree; afterwards it is only read, except that deleting a file or
/// folder takes its node out (<see cref="Business.FileActionService"/>). The root's <see cref="Name"/> is the full path that
/// was scanned; every other node's name is its own. Children are sorted by size, largest first.
/// </summary>
public sealed class ScanNode
{
    private static readonly List<ScanNode> NoChildren = [];

    public ScanNode(string name, NodeKind kind, ScanNode? parent = null)
    {
        Name = name;
        Kind = kind;
        Parent = parent;
    }

    public string Name { get; }

    /// <summary>
    /// The name a person reads: the name itself, except for a <see cref="NodeKind.Rest"/> node, whose stored and synced name is German data
    /// ("3 kleinere Elemente", <see cref="Business.TreeTools.Prune"/>) and is said again in the language in force.
    /// </summary>
    public string DisplayName
    {
        get
        {
            if (Kind != NodeKind.Rest)
            {
                return Name;
            }

            var digits = 0;
            while (digits < Name.Length && char.IsAsciiDigit(Name[digits]))
            {
                digits++;
            }

            if (digits == 0 || !long.TryParse(Name.AsSpan(0, digits), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var items))
            {
                return Name;
            }

            return items == 1 ? T("1 kleineres Element", "1 smaller item") : F("{0} kleinere Elemente", "{0} smaller items", items);
        }
    }

    public NodeKind Kind { get; }

    public ScanNode? Parent { get; internal set; }

    /// <summary>Bytes (of a folder: everything inside it).</summary>
    public long Size { get; internal set; }

    /// <summary>Files inside (a file: 1).</summary>
    public long FileCount { get; internal set; }

    /// <summary>Folders inside, all levels.</summary>
    public long FolderCount { get; internal set; }

    public DateTime LastWriteUtc { get; internal set; }

    /// <summary>The children, largest first (empty for files).</summary>
    public IReadOnlyList<ScanNode> Children => ChildList ?? NoChildren;

    internal List<ScanNode>? ChildList { get; set; }

    public bool IsFolder => Kind == NodeKind.Folder;

    public bool IsFile => Kind == NodeKind.File;

    public bool IsRoot => Parent is null;

    public bool HasChildren => ChildList is { Count: > 0 };

    /// <summary>The extension of a file in small letters without the dot ("" for none and for folders).</summary>
    public string Extension => Kind == NodeKind.File ? FileCategories.ExtensionOf(Name) : "";

    /// <summary>How deep below the root (the root: 0).</summary>
    public int Depth
    {
        get
        {
            var depth = 0;
            for (var node = Parent; node is not null; node = node.Parent)
            {
                depth++;
            }

            return depth;
        }
    }

    public ScanNode Root
    {
        get
        {
            var node = this;
            while (node.Parent is not null)
            {
                node = node.Parent;
            }

            return node;
        }
    }

    /// <summary>The full path on the file system (the root's name and the names below it).</summary>
    public string FullPath
    {
        get
        {
            if (Parent is null)
            {
                return Name;
            }

            var names = new Stack<string>();
            var node = this;
            while (node.Parent is not null)
            {
                names.Push(node.Name);
                node = node.Parent;
            }

            var path = node.Name;
            foreach (var name in names)
            {
                path = System.IO.Path.Join(path, name);
            }

            return path;
        }
    }

    /// <summary>The path below the root with '/' ("" for the root): the same thing in two analyses has the same key.</summary>
    public string RelativeKey
    {
        get
        {
            if (Parent is null)
            {
                return "";
            }

            var names = new Stack<string>();
            for (var node = this; node.Parent is not null; node = node.Parent)
            {
                names.Push(node.Name);
            }

            return string.Join('/', names);
        }
    }

    /// <summary>The nodes from the root down to this one.</summary>
    public IReadOnlyList<ScanNode> PathFromRoot()
    {
        var nodes = new List<ScanNode>();
        for (var node = this; node is not null; node = node.Parent)
        {
            nodes.Add(node);
        }

        nodes.Reverse();
        return nodes;
    }

    /// <summary>Every node below this one (depth first, this one first).</summary>
    public IEnumerable<ScanNode> DescendantsAndSelf()
    {
        var stack = new Stack<ScanNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            if (node.ChildList is { } children)
            {
                for (var index = children.Count - 1; index >= 0; index--)
                {
                    stack.Push(children[index]);
                }
            }
        }
    }

    /// <summary>The child with this name (case-insensitive on Windows and macOS).</summary>
    public ScanNode? FindChild(string name) =>
        ChildList?.FirstOrDefault(child => string.Equals(child.Name, name, PathComparison));

    /// <summary>The node at a <see cref="RelativeKey"/> below this root, or null.</summary>
    public ScanNode? FindByKey(string key)
    {
        if (key.Length == 0)
        {
            return this;
        }

        var node = this;
        foreach (var name in key.Split('/'))
        {
            node = node.FindChild(name);
            if (node is null)
            {
                return null;
            }
        }

        return node;
    }

    internal void AddChild(ScanNode child)
    {
        ChildList ??= [];
        ChildList.Add(child);
    }

    /// <summary>Takes a child out and makes every folder above it smaller by what it held.</summary>
    internal void RemoveChild(ScanNode child)
    {
        if (ChildList is null || !ChildList.Remove(child))
        {
            return;
        }

        child.Parent = null;
        for (var node = this; node is not null; node = node.Parent)
        {
            node.Size -= child.Size;
            node.FileCount -= child.FileCount;
            node.FolderCount -= child.FolderCount + (child.IsFolder ? 1 : 0);
        }
    }

    /// <summary>Sorts the children of every folder, largest first.</summary>
    internal void SortBySize()
    {
        foreach (var node in DescendantsAndSelf())
        {
            node.ChildList?.Sort(static (a, b) => b.Size.CompareTo(a.Size) is var bySize and not 0 ? bySize : string.CompareOrdinal(a.Name, b.Name));
        }
    }

    public override string ToString() => $"{Name} ({Size} B)";

    /// <summary>Paths compare without case on Windows and macOS (their usual file systems), with case elsewhere.</summary>
    public static StringComparison PathComparison => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    public static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
}
