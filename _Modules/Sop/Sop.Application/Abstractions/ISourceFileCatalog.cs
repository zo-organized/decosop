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
/// A Word original converted to page content. <see cref="Source"/> names exactly the bytes converted;
/// <see cref="Html"/> is null when the file could not be read or converted.
/// </summary>
public sealed record WordConversion(SourceFileHash Source, string? Html);

/// <summary>Converts a Word original to the Binder's house style, as the importer does. Implemented by the host.</summary>
public interface IWordSourceConverter
{
    /// <summary>Reads and converts the file the catalog ID currently points at. Slow: call it outside a write scope.</summary>
    Task<WordConversion> ConvertAsync(int catalogId, CancellationToken ct = default);
}

/// <summary>Whether a Word original is still in the synced SOP folder.</summary>
public enum SourcePresence
{
    Present,

    /// <summary>The folder could be read and the file is not there.</summary>
    Absent,

    /// <summary>The synced folder could not be read: nothing is known, so the file is never taken as gone.</summary>
    Unreadable,
}

/// <summary>
/// What the server can see of an archive move (§8.4, Jennifer's §10 item 5 decision: hash-only, no
/// manual override). It never moves anything.
/// </summary>
public interface IArchiveLocations
{
    /// <summary>Whether the Word original is still at its place under the SOP root.</summary>
    Task<SourcePresence> SourcePresenceAsync(string sourceRelativePath, CancellationToken ct = default);

    /// <summary>
    /// The file's hash in the archive folder, or null when the server cannot read the archive (no
    /// archive folder configured, or not reachable). Refuses a path that leaves the archive folder.
    /// </summary>
    Task<SourceFileHash?> HashInArchiveAsync(string archivedRelativePath, CancellationToken ct = default);
}

/// <summary>Told after a committed change, so open screens and the search index refresh.</summary>
public interface ISopNotifier
{
    Task SopPagesChangedAsync();
}
