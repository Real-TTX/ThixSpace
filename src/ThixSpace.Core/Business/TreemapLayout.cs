using ThixSpace.Core.Models;

namespace ThixSpace.Core.Business;

/// <summary>One rectangle of the map: the node, where it is, how deep, and whether its children are drawn inside it.</summary>
public readonly record struct TreemapTile(ScanNode Node, double X, double Y, double Width, double Height, int Depth, bool IsLeaf)
{
    public bool Contains(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
}

/// <summary>
/// The squarified treemap (Bruls, Huizing, van Wijk): every folder is a rectangle, its children fill it in proportion to their
/// size, laid out in rows that keep the rectangles as square as possible. Folders keep a small margin, so the groups stay
/// visible; what is smaller than <see cref="MinimumTileSize"/> pixels is not laid out on its own (its folder shows it).
/// Pure and deterministic: the UI draws the tiles, the tests check them.
/// </summary>
public static class TreemapLayout
{
    /// <summary>Children narrower or lower than this (pixels) are not laid out.</summary>
    public const double MinimumTileSize = 3;

    /// <summary>The most tiles one map gets (a drive with millions of files is still drawn quickly).</summary>
    public const int MaximumTiles = 250_000;

    /// <summary>Tiles in drawing order (a folder before what is inside it).</summary>
    public static List<TreemapTile> Layout(ScanNode root, double width, double height)
    {
        var tiles = new List<TreemapTile>();
        if (width < 1 || height < 1 || root.Size <= 0)
        {
            return tiles;
        }

        var queue = new Queue<(ScanNode Node, double X, double Y, double W, double H, int Depth)>();
        queue.Enqueue((root, 0, 0, width, height, 0));
        while (queue.Count > 0)
        {
            var (node, x, y, w, h, depth) = queue.Dequeue();
            var index = tiles.Count;
            tiles.Add(new TreemapTile(node, x, y, w, h, depth, IsLeaf: true));
            if (!node.HasChildren || tiles.Count >= MaximumTiles)
            {
                continue;
            }

            // a margin around the children: two pixels for the first levels, one below, none when it would eat the tile
            var inset = depth == 0 ? 0 : depth <= 2 ? 2 : 1;
            if (w - 2 * inset < MinimumTileSize || h - 2 * inset < MinimumTileSize || w < 10 || h < 10)
            {
                inset = 0;
            }

            var children = node.Children.Where(child => child.Size > 0).ToList();
            if (children.Count == 0)
            {
                continue;
            }

            var placed = 0;
            foreach (var (child, cx, cy, cw, ch) in Squarify(children, x + inset, y + inset, w - 2 * inset, h - 2 * inset))
            {
                if (cw < MinimumTileSize || ch < MinimumTileSize)
                {
                    continue;
                }

                queue.Enqueue((child, cx, cy, cw, ch, depth + 1));
                placed++;
            }

            if (placed > 0)
            {
                tiles[index] = tiles[index] with { IsLeaf = false };
            }
        }

        // breadth first gives parents before children, which is the drawing order
        return tiles;
    }

    /// <summary>The deepest tile at a point (the tiles of <see cref="Layout"/>), or null.</summary>
    public static TreemapTile? HitTest(IReadOnlyList<TreemapTile> tiles, double x, double y)
    {
        for (var index = tiles.Count - 1; index >= 0; index--)
        {
            if (tiles[index].Contains(x, y))
            {
                return tiles[index];
            }
        }

        return null;
    }

    /// <summary>Lays out <paramref name="items"/> (largest first, sizes above 0) in the rectangle.</summary>
    internal static IEnumerable<(ScanNode Node, double X, double Y, double W, double H)> Squarify(IReadOnlyList<ScanNode> items, double x, double y, double w, double h)
    {
        double total = 0;
        foreach (var item in items)
        {
            total += item.Size;
        }

        if (total <= 0 || w <= 0 || h <= 0)
        {
            yield break;
        }

        var scale = w * h / total;
        var start = 0;
        while (start < items.Count)
        {
            var shortSide = Math.Min(w, h);
            var rowArea = items[start].Size * scale;
            var rowMin = rowArea;
            var rowMax = rowArea;
            var worst = Worst(rowArea, rowMin, rowMax, shortSide);
            var end = start + 1;
            while (end < items.Count)
            {
                var area = items[end].Size * scale;
                var next = Worst(rowArea + area, Math.Min(rowMin, area), Math.Max(rowMax, area), shortSide);
                if (next > worst)
                {
                    break;
                }

                rowArea += area;
                rowMin = Math.Min(rowMin, area);
                rowMax = Math.Max(rowMax, area);
                worst = next;
                end++;
            }

            var isLast = end >= items.Count;
            if (w >= h)
            {
                // a column at the left
                var columnWidth = isLast ? w : rowArea / h;
                var cy = y;
                for (var index = start; index < end; index++)
                {
                    var itemHeight = index == end - 1 ? y + h - cy : items[index].Size * scale / columnWidth;
                    yield return (items[index], x, cy, columnWidth, itemHeight);
                    cy += itemHeight;
                }

                x += columnWidth;
                w -= columnWidth;
            }
            else
            {
                // a row at the top
                var rowHeight = isLast ? h : rowArea / w;
                var cx = x;
                for (var index = start; index < end; index++)
                {
                    var itemWidth = index == end - 1 ? x + w - cx : items[index].Size * scale / rowHeight;
                    yield return (items[index], cx, y, itemWidth, rowHeight);
                    cx += itemWidth;
                }

                y += rowHeight;
                h -= rowHeight;
            }

            start = end;
        }
    }

    /// <summary>The worst aspect ratio of a row with this area, smallest and largest item along a side of this length.</summary>
    private static double Worst(double rowArea, double min, double max, double side)
    {
        var sideSquared = side * side;
        var areaSquared = rowArea * rowArea;
        return Math.Max(sideSquared * max / areaSquared, areaSquared / (sideSquared * min));
    }
}
