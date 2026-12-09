using Sop.Domain;

namespace Sop.Application.Queries.GetArchiveBatch;

/// <summary>One batch's manifest (Appendix A 4.16): exactly the files prepared, in a stable order, with their evidence. Read-only.</summary>
public sealed record GetArchiveBatchQuery(int BatchId);

public sealed record ArchiveManifestRow(
    int ArchiveEntryId, int SopId, string Title, string SourceRelativePath, string ExpectedHash,
    ArchiveEntryStatus Status, string? ArchivedPath, ArchiveVerification? Verification, DateTime? VerifiedAt, string? VerifiedBy);

public sealed record ArchiveManifest(int BatchId, string Department, DateTime PreparedAt, string? PreparedBy, IReadOnlyList<ArchiveManifestRow> Rows)
{
    public bool IsComplete => Rows.Count > 0 && Rows.All(r => r.Status == ArchiveEntryStatus.Verified);
}
