namespace ThixSpace.Core.Models;

public enum SourceKind
{
    /// <summary>A drive or folder of this computer.</summary>
    Local = 0,

    /// <summary>A share in the network (SMB): <c>\\server\share</c> or <c>smb://server/share</c>.</summary>
    Smb = 1,
}

/// <summary>Whether a row still has to go to the cloud.</summary>
public enum SyncState
{
    Synced = 0,
    Pending = 1,

    /// <summary>The cloud refused it: it stays on this computer only.</summary>
    LocalOnly = 2,
}

/// <summary>
/// A place ThixSpace analyses: a drive, a folder or an SMB share. Sources are kept the same on every device of a cloud account;
/// a local source belongs to the computer in <see cref="DeviceName"/> (only there it can be analysed), a share can be analysed
/// anywhere. The password of a share never leaves this computer (<see cref="HasPassword"/>).
/// </summary>
public sealed record ScanSource
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = "";

    public SourceKind Kind { get; init; }

    /// <summary>The path as the user entered it (a local path, <c>\\server\share\folder</c> or <c>smb://server/share/folder</c>).</summary>
    public string Path { get; init; } = "";

    /// <summary>The user name for a share (empty: the sign-in of the computer).</summary>
    public string UserName { get; init; } = "";

    /// <summary>The computer a local source belongs to (empty for a share).</summary>
    public string DeviceName { get; init; } = "";

    /// <summary>A password is kept for the share on this computer (protected, never synced).</summary>
    public bool HasPassword { get; init; }

    public DateTimeOffset CreateDate { get; init; }

    /// <summary>The last change (the cloud: the last writer wins by this).</summary>
    public DateTimeOffset UpdateDate { get; init; }

    public SyncState SyncState { get; init; }

    public bool IsShare => Kind == SourceKind.Smb;
}
