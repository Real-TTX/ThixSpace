using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;
using ThixSpace.Core.Platform;

namespace ThixSpace.Core.Business;

/// <summary>What deleting did: the bytes freed and whether the system can bring it back (trash / recycle bin).</summary>
public sealed record DeleteResult(string Name, long Bytes, bool MovedToTrash);

/// <summary>
/// Opening, showing and deleting what the map shows. Every check is here, whatever the UI offers: the thing must be a real file or
/// folder of the analysed place (no sum of small things, never the analysed folder itself, nothing outside it), it must still be
/// there, and deleting must be allowed (policy DisableDelete). Local things go to the trash; a share has none, there it is gone.
/// </summary>
public static class FileActionService
{
    public static void Open(ScanNode node)
    {
        var path = CheckedPath(node, allowRoot: true);
        try
        {
            FileSystemActions.Open(path);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new BusinessException(F("„{0}“ ließ sich nicht öffnen: {1}", "“{0}” could not be opened: {1}", node.Name, exception.Message));
        }
    }

    /// <summary>Shows the thing in Explorer / Finder.</summary>
    public static void Reveal(ScanNode node)
    {
        var path = CheckedPath(node, allowRoot: true);
        try
        {
            FileSystemActions.Reveal(path);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new BusinessException(F("Der Ordner ließ sich nicht öffnen: {0}", "The folder could not be opened: {0}", exception.Message));
        }
    }

    /// <summary>True when the thing would go to the trash (false: a share, deleted for good).</summary>
    public static bool UsesTrash(Analysis analysis) => SourceService.Get(analysis.SourceId) is not { IsShare: true } && !IsNetworkPath(analysis.Path);

    /// <summary>Whether the UI should offer "Löschen" for the node at all (the policy, a real thing below the root).</summary>
    public static bool CanDelete(ScanNode? node) =>
        node is { IsRoot: false } && node.Kind != NodeKind.Rest && !AccessPolicy.IsDeleteDisabled;

    /// <summary>Deletes a file or folder of an analysis and takes it out of its tree.</summary>
    public static DeleteResult Delete(Analysis analysis, ScanNode node)
    {
        AccessPolicy.EnsureDeleteAllowed();
        if (ScanService.Current is { } running && running.SourceId == analysis.SourceId)
        {
            throw new BusinessException(T("Während die Quelle analysiert wird, wird nichts gelöscht.", "Nothing is deleted while the source is being analyzed."));
        }

        var path = CheckedPath(node, allowRoot: false);
        var useTrash = UsesTrash(analysis);
        bool movedToTrash;
        try
        {
            movedToTrash = FileSystemActions.Delete(path, useTrash);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Warning($"Delete failed: {exception.GetType().Name}");
            throw new BusinessException(F("„{0}“ ließ sich nicht löschen: {1}", "“{0}” could not be deleted: {1}", node.Name, exception.Message));
        }

        if (File.Exists(path) || Directory.Exists(path))
        {
            throw new BusinessException(F("„{0}“ ist noch da – vielleicht ist es geöffnet oder schreibgeschützt.", "“{0}” is still there – maybe it is open or read-only.", node.Name));
        }

        var result = new DeleteResult(node.Name, node.Size, movedToTrash);
        node.Parent?.RemoveChild(node);
        Log.Info($"Deleted a {(node.IsFolder ? "folder" : "file")} of {node.Size} bytes ({(movedToTrash ? "trash" : "for good")})");
        AnalysisService.OnTreeChanged(analysis.Id);
        return result;
    }

    /// <summary>The full path of the node after the checks: a real thing, inside its root, still there.</summary>
    private static string CheckedPath(ScanNode node, bool allowRoot)
    {
        if (node.Kind == NodeKind.Rest)
        {
            throw new BusinessException(T("Das ist eine Zusammenfassung kleiner Elemente, keine einzelne Datei.", "This is a summary of small items, not a single file."));
        }

        if (node.IsRoot && !allowRoot)
        {
            throw new BusinessException(T("Der analysierte Ordner selbst wird nicht gelöscht – nur was darin liegt.", "The analyzed folder itself is not deleted – only what is in it."));
        }

        var root = Path.GetFullPath(node.Root.Name);
        var path = Path.GetFullPath(node.FullPath);
        if (!node.IsRoot && !path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, ScanNode.PathComparison))
        {
            throw new BusinessException(T("Das liegt außerhalb der analysierten Quelle.", "That is outside the analyzed source."));
        }

        if (!File.Exists(path) && !Directory.Exists(path))
        {
            throw new BusinessException(F("„{0}“ gibt es nicht mehr (oder die Quelle ist gerade nicht erreichbar).", "“{0}” no longer exists (or the source cannot be reached right now).", node.Name));
        }

        return path;
    }

    private static bool IsNetworkPath(string path) => NetworkShares.Parse(path) is not null;
}
