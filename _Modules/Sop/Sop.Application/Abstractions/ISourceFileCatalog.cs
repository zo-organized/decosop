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

/// <summary>Told after a committed change, so open screens and the search index refresh.</summary>
public interface ISopNotifier
{
    Task SopPagesChangedAsync();
}
