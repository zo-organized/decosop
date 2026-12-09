using Sop.Domain;

namespace Sop.Application.Queries.GetArchiveOverview;

/// <summary>
/// The archive screen (§8.4, Appendix A 4.15–4.16): each department's Word originals still to
/// archive, the batches, and the archive inventory (every verified move). Reads stored facts only:
/// no file is hashed, scanned or moved.
/// </summary>
public sealed record GetArchiveOverviewQuery;

public sealed record ArchiveDepartment(string Name, int Waiting, int Archived);

/// <summary>A batch: <paramref name="Entries"/> in play (pending or verified), and how many were superseded.</summary>
public sealed record ArchiveBatchSummary(int BatchId, string Department, DateTime PreparedAt, string? PreparedBy, int Entries, int Verified, int Superseded = 0)
{
    public bool IsComplete => Entries > 0 && Verified == Entries;
}

/// <summary>One verified move: where the Word original went, and how it was verified.</summary>
public sealed record ArchiveInventoryRow(
    int SopId, int BatchId, string SourceRelativePath, string ArchivedPath, ArchiveVerification Verification, DateTime VerifiedAt, string? VerifiedBy);

public sealed record ArchiveOverview(
    bool MigrationClosed, IReadOnlyList<ArchiveDepartment> Departments, IReadOnlyList<ArchiveBatchSummary> Batches, IReadOnlyList<ArchiveInventoryRow> Inventory);
