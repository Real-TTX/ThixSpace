using ThixSpace.Core.Infrastructure;
using ThixSpace.Core.Models;
using ThixSpace.Core.Platform;

namespace ThixSpace.Core.Business;

/// <summary>What the form of a source sends: name, kind, path and, for a share, the sign-in.</summary>
public sealed record SourceInput(string Name, SourceKind Kind, string Path, string UserName = "", string? Password = null);

/// <summary>
/// The sources (create, change, delete, list). Every check lives here: required fields, a path that exists (a local source on this
/// computer), a share address that can be read, no source twice, the policies. A local source belongs to the computer that made it;
/// a share belongs to everybody. The password of a share is kept protected on this computer and never synced.
/// </summary>
public static class SourceService
{
    public const int MaxNameLength = 80;

    private static readonly object Gate = new();
    private static List<ScanSource>? _cache;

    /// <summary>Raised after every change (here or from the cloud), on any thread.</summary>
    public static event EventHandler? Changed;

    /// <summary>Every source, by name.</summary>
    public static IReadOnlyList<ScanSource> List()
    {
        lock (Gate)
        {
            return _cache ??= SpaceStore.LoadSources();
        }
    }

    public static ScanSource? Get(Guid id) => List().FirstOrDefault(source => source.Id == id);

    /// <summary>True when this computer can analyse the source: a share always, a local source only on its own computer.</summary>
    public static bool CanScanHere(ScanSource source) =>
        source.IsShare ? !AccessPolicy.AreSharesDisabled : string.Equals(source.DeviceName, AppInfo.MachineName, StringComparison.OrdinalIgnoreCase);

    /// <summary>"Dieser Computer", "ANNA-PC" or "Netzwerk".</summary>
    public static string PlaceOf(ScanSource source) =>
        source.IsShare ? "Netzwerk" : CanScanHere(source) ? "Dieser Computer" : source.DeviceName;

    public static ScanSource Create(SourceInput input)
    {
        var (name, path, userName) = Validate(input, null);
        var now = AppClock.UtcNow;
        var source = new ScanSource
        {
            Name = name,
            Kind = input.Kind,
            Path = path,
            UserName = userName,
            DeviceName = input.Kind == SourceKind.Local ? AppInfo.MachineName : "",
            CreateDate = now,
            UpdateDate = now,
            SyncState = SyncState.Pending,
        };
        var protectedPassword = ProtectPassword(source.Id, input);
        SpaceStore.SaveSource(source with { HasPassword = protectedPassword.Length > 0 }, protectedPassword);
        Log.Info($"Source created ({source.Kind})");
        Refresh();
        SyncService.Kick();
        return Get(source.Id)!;
    }

    /// <summary>Changes a source. <see cref="SourceInput.Password"/> null keeps the stored password, "" removes it.</summary>
    public static ScanSource Update(Guid id, SourceInput input)
    {
        var existing = Get(id) ?? throw new BusinessException("Diese Quelle gibt es nicht mehr.");
        if (existing.Kind == SourceKind.Local && input.Kind == SourceKind.Local && !CanScanHere(existing)
            && !string.Equals(existing.Path, input.Path.Trim(), StringComparison.Ordinal))
        {
            throw new BusinessException($"Der Pfad einer Quelle von {existing.DeviceName} lässt sich nur dort ändern.", nameof(SourceInput.Path));
        }

        var (name, path, userName) = Validate(input, existing);
        var source = existing with
        {
            Name = name,
            Kind = input.Kind,
            Path = path,
            UserName = userName,
            DeviceName = input.Kind == SourceKind.Local ? (existing.Kind == SourceKind.Local ? existing.DeviceName : AppInfo.MachineName) : "",
            UpdateDate = AppClock.UtcNow,
            SyncState = SyncState.Pending,
        };
        string? protectedPassword = null;
        if (input.Kind == SourceKind.Local || input.Password is not null)
        {
            protectedPassword = ProtectPassword(source.Id, input);
        }

        SpaceStore.SaveSource(source, protectedPassword);
        Refresh();
        SyncService.Kick();
        return Get(id)!;
    }

    /// <summary>Deletes a source and every analysis of it (on every device of the cloud account).</summary>
    public static void Delete(Guid id)
    {
        if (Get(id) is null)
        {
            throw new BusinessException("Diese Quelle gibt es nicht mehr.");
        }

        if (ScanService.Current is { } running && running.SourceId == id)
        {
            throw new BusinessException("Diese Quelle wird gerade analysiert. Bitte warte, bis die Analyse fertig ist, oder brich sie ab.");
        }

        var connected = SettingsService.Get().Cloud.IsConnected;
        foreach (var analysis in AnalysisService.List(id))
        {
            AnalysisService.DeleteSilently(analysis.Id, connected);
        }

        TokenStore.Delete(PasswordKey(id));
        SpaceStore.DeleteSource(id, AppClock.UtcNow, keepTombstone: connected);
        Log.Info("Source deleted");
        Refresh();
        AnalysisService.Refresh();
        SyncService.Kick();
    }

    /// <summary>The drives (and on macOS the startup volume) of this computer that are no source yet.</summary>
    public static List<SourceInput> SuggestedDrives()
    {
        var existing = List().Where(source => source.Kind == SourceKind.Local && CanScanHere(source))
            .Select(source => NormalizePath(source.Path)).ToHashSet(ScanNode.PathComparer);
        var suggestions = new List<SourceInput>();
        if (OperatingSystem.IsMacOS())
        {
            if (!existing.Contains("/"))
            {
                suggestions.Add(new SourceInput("Macintosh HD", SourceKind.Local, "/"));
            }

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!existing.Contains(NormalizePath(home)))
            {
                suggestions.Add(new SourceInput("Benutzerordner", SourceKind.Local, home));
            }

            return suggestions;
        }

        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady || existing.Contains(NormalizePath(drive.RootDirectory.FullName)))
                {
                    continue;
                }

                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Lokaler Datenträger" : drive.VolumeLabel;
                suggestions.Add(new SourceInput($"{label} ({drive.Name.TrimEnd('\\')})", SourceKind.Local, drive.RootDirectory.FullName));
            }
            catch (IOException)
            {
                // a drive that went away meanwhile
            }
        }

        return suggestions;
    }

    /// <summary>First start: the drives of this computer become sources (once; deleting them later is the user's choice).</summary>
    public static void OfferDrivesOnce()
    {
        if (SettingsService.Get().DrivesOffered)
        {
            return;
        }

        SettingsService.Remember(settings => settings with { DrivesOffered = true });
        if (List().Any(source => CanScanHere(source)))
        {
            return;
        }

        foreach (var drive in SuggestedDrives().Take(OperatingSystem.IsMacOS() ? 1 : 8))
        {
            try
            {
                Create(drive);
            }
            catch (BusinessException exception)
            {
                Log.Warning($"Drive not added as a source: {exception.Message}");
            }
        }
    }

    /// <summary>
    /// The folder to read for a source: a local path as it is, a share connected first (with the stored password). Throws a
    /// <see cref="BusinessException"/> when this computer cannot read it.
    /// </summary>
    public static async Task<string> ResolvePathAsync(ScanSource source, CancellationToken cancellationToken)
    {
        if (!CanScanHere(source))
        {
            throw new BusinessException(source.IsShare
                ? "Netzwerkfreigaben wurden von einem Administrator deaktiviert (Richtlinie DisableShares)."
                : $"„{source.Name}“ ist ein Laufwerk von {source.DeviceName} und lässt sich nur dort analysieren.");
        }

        if (!source.IsShare)
        {
            if (!Directory.Exists(source.Path))
            {
                throw new BusinessException($"{source.Path} gibt es auf diesem Computer nicht (mehr).");
            }

            return source.Path;
        }

        var address = NetworkShares.Parse(source.Path) ?? throw new BusinessException("Die Adresse der Freigabe ist ungültig.");
        var password = source.HasPassword ? TokenStore.Read(PasswordKey(source.Id), SpaceStore.ReadProtectedPassword(source.Id)) : null;
        return await NetworkShares.ConnectAsync(address, source.UserName, password, source.Id, cancellationToken);
    }

    /// <summary>The cloud brought a source (new or changed).</summary>
    internal static void ApplyRemote(ScanSource source)
    {
        SpaceStore.SaveSource(source with { SyncState = SyncState.Synced, HasPassword = false }, protectedPassword: null);
        Refresh();
    }

    /// <summary>The cloud says a source was deleted elsewhere: it goes here too, with its analyses.</summary>
    internal static void ApplyRemoteDelete(Guid id)
    {
        foreach (var analysis in AnalysisService.List(id))
        {
            SpaceStore.DeleteAnalysis(analysis.Id, AppClock.UtcNow, keepTombstone: false);
        }

        TokenStore.Delete(PasswordKey(id));
        SpaceStore.DeleteSource(id, AppClock.UtcNow, keepTombstone: false);
        Refresh();
        AnalysisService.Refresh();
    }

    /// <summary>Tests: forget what was read (silently, nobody is told).</summary>
    internal static void ResetForTests()
    {
        lock (Gate)
        {
            _cache = null;
        }
    }

    /// <summary>Reads the store again and tells whoever listens.</summary>
    internal static void Refresh()
    {
        lock (Gate)
        {
            _cache = null;
        }

        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>"C:\" and "C:" and "c:\\" are the same; a trailing separator does not count (except for a root).</summary>
    public static string NormalizePath(string path)
    {
        var trimmed = path.Trim();
        if (trimmed.Length == 2 && trimmed[1] == ':')
        {
            trimmed += Path.DirectorySeparatorChar;
        }

        try
        {
            trimmed = Path.GetFullPath(trimmed);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return trimmed;
        }

        var root = Path.GetPathRoot(trimmed);
        return trimmed.Length > (root?.Length ?? 0) ? trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : trimmed;
    }

    private static (string Name, string Path, string UserName) Validate(SourceInput input, ScanSource? existing)
    {
        var name = input.Name.Trim();
        if (name.Length == 0)
        {
            throw new BusinessException("Bitte einen Namen angeben.", nameof(SourceInput.Name));
        }

        if (name.Length > MaxNameLength)
        {
            throw new BusinessException($"Der Name ist zu lang (höchstens {MaxNameLength} Zeichen).", nameof(SourceInput.Name));
        }

        if (!Enum.IsDefined(input.Kind))
        {
            throw new BusinessException("Diese Art von Quelle gibt es nicht.", nameof(SourceInput.Kind));
        }

        if (string.IsNullOrWhiteSpace(input.Path))
        {
            throw new BusinessException(input.Kind == SourceKind.Smb ? "Bitte die Adresse der Freigabe angeben." : "Bitte einen Ordner oder ein Laufwerk wählen.", nameof(SourceInput.Path));
        }

        string path;
        var userName = "";
        if (input.Kind == SourceKind.Smb)
        {
            AccessPolicy.EnsureSharesAllowed();
            var address = NetworkShares.Parse(input.Path)
                          ?? throw new BusinessException(@"Das ist keine Freigabe. Beispiele: \\nas\daten oder smb://nas/daten", nameof(SourceInput.Path));
            path = OperatingSystem.IsWindows() ? address.Unc : address.Url;
            userName = input.UserName.Trim();
            if (userName.Length == 0 && !string.IsNullOrEmpty(input.Password))
            {
                throw new BusinessException("Zum Passwort gehört ein Benutzername.", nameof(SourceInput.UserName));
            }
        }
        else
        {
            // a share typed as a local folder (checked before the path is made full: on macOS "\\nas\x" is a name in the current folder)
            if (NetworkShares.Parse(input.Path) is not null)
            {
                throw new BusinessException("Das ist eine Netzwerkfreigabe: bitte die Art „Netzwerkfreigabe (SMB)“ wählen.", nameof(SourceInput.Kind));
            }

            path = NormalizePath(input.Path);
            var ownLocal = existing is null || existing.Kind != SourceKind.Local || CanScanHere(existing);
            if (ownLocal && !Directory.Exists(path))
            {
                throw new BusinessException($"{path} gibt es auf diesem Computer nicht.", nameof(SourceInput.Path));
            }
        }

        var device = input.Kind == SourceKind.Local ? existing is { Kind: SourceKind.Local } ? existing.DeviceName : AppInfo.MachineName : "";
        var duplicate = List().FirstOrDefault(source => source.Id != existing?.Id && source.Kind == input.Kind
            && string.Equals(source.DeviceName, device, StringComparison.OrdinalIgnoreCase)
            && string.Equals(NormalizeForCompare(source.Path), NormalizeForCompare(path), ScanNode.PathComparison));
        if (duplicate is not null)
        {
            throw new BusinessException($"Diesen Ort gibt es schon als Quelle „{duplicate.Name}“.", nameof(SourceInput.Path));
        }

        return (name, path, userName);
    }

    private static string NormalizeForCompare(string path) => NetworkShares.Parse(path) is { } address ? address.Url : NormalizePath(path);

    /// <summary>Keeps the password of a share protected (DPAPI / Keychain); returns what the store keeps ("" for none).</summary>
    private static string ProtectPassword(Guid id, SourceInput input)
    {
        if (input.Kind != SourceKind.Smb || string.IsNullOrEmpty(input.Password))
        {
            TokenStore.Delete(PasswordKey(id));
            return "";
        }

        var stored = TokenStore.Save(PasswordKey(id), input.Password);
        // the Keychain keeps it itself; the store only notes that there is one
        return stored.Length > 0 ? stored : "keychain";
    }

    private static string PasswordKey(Guid id) => $"smb:{id:N}";
}
