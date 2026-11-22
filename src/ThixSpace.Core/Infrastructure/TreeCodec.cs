using System.IO.Compression;
using ThixSpace.Core.Models;

namespace ThixSpace.Core.Infrastructure;

/// <summary>
/// A tree as bytes (the local store) and as text (the cloud): depth first, every node its kind, name, size, counts, time and
/// number of children; compressed with Brotli. Version byte first, so a later format can still read old trees.
/// </summary>
internal static class TreeCodec
{
    private const byte FormatVersion = 1;

    public static byte[] Encode(ScanNode root)
    {
        using var buffer = new MemoryStream();
        using (var compressed = new BrotliStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        using (var writer = new BinaryWriter(compressed, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(FormatVersion);
            Write(writer, root);
        }

        return buffer.ToArray();
    }

    public static ScanNode Decode(byte[] bytes)
    {
        using var buffer = new MemoryStream(bytes);
        using var compressed = new BrotliStream(buffer, CompressionMode.Decompress);
        using var reader = new BinaryReader(compressed, System.Text.Encoding.UTF8);
        var version = reader.ReadByte();
        if (version != FormatVersion)
        {
            throw new InvalidDataException($"Unknown tree format {version}");
        }

        return Read(reader, null);
    }

    public static string EncodeText(ScanNode root) => Convert.ToBase64String(Encode(root));

    public static ScanNode DecodeText(string text) => Decode(Convert.FromBase64String(text));

    private static void Write(BinaryWriter writer, ScanNode root)
    {
        // iterative: a deep tree must not end the program with a stack overflow
        var stack = new Stack<ScanNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            writer.Write((byte)node.Kind);
            writer.Write(node.Name);
            writer.Write7BitEncodedInt64(node.Size);
            writer.Write7BitEncodedInt64(node.FileCount);
            writer.Write7BitEncodedInt64(node.FolderCount);
            writer.Write7BitEncodedInt64(node.LastWriteUtc.Ticks);
            writer.Write7BitEncodedInt(node.Children.Count);
            for (var index = node.Children.Count - 1; index >= 0; index--)
            {
                stack.Push(node.Children[index]);
            }
        }
    }

    private static ScanNode Read(BinaryReader reader, ScanNode? parent)
    {
        ScanNode? root = null;
        var pending = new Stack<(ScanNode Node, int Remaining)>();
        do
        {
            var kind = (NodeKind)reader.ReadByte();
            var node = new ScanNode(reader.ReadString(), kind, pending.Count > 0 ? pending.Peek().Node : parent)
            {
                Size = reader.Read7BitEncodedInt64(),
                FileCount = reader.Read7BitEncodedInt64(),
                FolderCount = reader.Read7BitEncodedInt64(),
                LastWriteUtc = new DateTime(Math.Clamp(reader.Read7BitEncodedInt64(), DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc),
            };
            var childCount = reader.Read7BitEncodedInt();
            if (pending.Count > 0)
            {
                var (parentNode, remaining) = pending.Pop();
                parentNode.AddChild(node);
                if (remaining > 1)
                {
                    pending.Push((parentNode, remaining - 1));
                }
            }
            else
            {
                root = node;
            }

            if (childCount > 0)
            {
                pending.Push((node, childCount));
            }
        }
        while (pending.Count > 0);

        return root!;
    }
}
