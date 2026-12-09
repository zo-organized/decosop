using Sop.Domain;

namespace Sop.Application.Queries.GetArchiveBatch;

/// <summary>One batch's manifest (Appendix A 4.16): exactly the files prepared, in a stable order, with their evidence. Read-only.</summary>
public sealed record GetArchiveBatchQuery(int BatchId);

public sealed record ArchiveManifestRow(
    int ArchiveEntryId, int SopId, string Title, string SourceRelativePath, string ExpectedHash,
    ArchiveEntryStatus Status, string? ArchivedPath, ArchiveVerification? Verification, DateTime? VerifiedAt, string? VerifiedBy,
    DateTime? SupersededAt = null, string? SupersededReason = null)
{
    /// <summary>Only a pending row can be confirmed; superseded and verified rows are history.</summary>
    public bool CanConfirm => Status == ArchiveEntryStatus.Pending;
}

public sealed record ArchiveManifest(int BatchId, string Department, DateTime PreparedAt, string? PreparedBy, IReadOnlyList<ArchiveManifestRow> Rows)
{
    /// <summary>Every row still in play is verified; superseded rows are history.</summary>
    public bool IsComplete => Rows.Any(r => r.Status != ArchiveEntryStatus.Superseded)
                              && Rows.Where(r => r.Status != ArchiveEntryStatus.Superseded).All(r => r.Status == ArchiveEntryStatus.Verified);
}
