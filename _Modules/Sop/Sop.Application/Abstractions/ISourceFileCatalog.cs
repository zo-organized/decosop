namespace Sop.Application.Abstractions;

public enum SourceFileStatus { Found, Missing, Unreadable }

/// <summary>A Word original's content hash (lower-case hex SHA-256), when it could be read.</summary>
public sealed record SourceFileHash(SourceFileStatus Status, string? Sha256)
{
    public static SourceFileHash Missing { get; } = new(SourceFileStatus.Missing, null);
    public static SourceFileHash Unreadable { get; } = new(SourceFileStatus.Unreadable, null);
}

/// <summary>
/// The synced-file catalog, as the Sop module needs it (File capability, by catalog ID only).
/// Implemented by the host over today's catalog and folder sync settings.
/// </summary>
public interface ISourceFileCatalog
{
    /// <summary>Hashes the file the catalog ID currently points at. Reads content, so call it outside a write scope.</summary>
    Task<SourceFileHash> HashAsync(int catalogId, CancellationToken ct = default);
}

/// <summary>
/// What the server can see of an archive move (§8.4, §10 item 5). It never moves anything.
/// </summary>
public interface IArchiveLocations
{
    /// <summary>
    /// Whether a person may confirm a move the server cannot check (the archive folder cannot be
    /// read). Off unless Jennifer approves that method (§10 item 5); then such a move is recorded
    /// as confirmed by that profile, never as machine-verified.
    /// </summary>
    bool PersonMayConfirm { get; }

    /// <summary>True while the Word original is still at its place under the SOP root (it has not been moved yet).</summary>
    Task<bool> SourceStillPresentAsync(string sourceRelativePath, CancellationToken ct = default);

    /// <summary>
    /// The file's hash in the archive folder, or null when the server cannot read the archive (no
    /// archive folder configured, or not reachable): then the move is confirmed by a person.
    /// Refuses a path that leaves the archive folder.
    /// </summary>
    Task<SourceFileHash?> HashInArchiveAsync(string archivedRelativePath, CancellationToken ct = default);
}

/// <summary>Told after a committed change, so open screens and the search index refresh.</summary>
public interface ISopNotifier
{
    Task SopPagesChangedAsync();
}
