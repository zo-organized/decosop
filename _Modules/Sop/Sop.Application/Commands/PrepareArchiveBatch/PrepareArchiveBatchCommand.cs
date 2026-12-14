namespace Sop.Application.Commands.PrepareArchiveBatch;

/// <summary>
/// Lists the next Word originals of one department to move to the archive by hand (§8.4,
/// Appendix A 4.15): at most <see cref="Sop.Domain.ArchiveBatch.MaxEntries"/> Official SOPs
/// published at go-live whose Word file still has exactly the reviewed (or reconciled)
/// fingerprint. <see cref="CandidateIds"/>, when given, limits the choice to those SOPs.
/// <see cref="RequestKey"/> makes a retried request return the same batch. Nothing is moved.
/// </summary>
public sealed record PrepareArchiveBatchCommand(
    string Department, IReadOnlyCollection<int>? CandidateIds, string RequestKey, string? PreparedBy);

public sealed record ArchiveSkip(int SopId, string? SourceRelativePath, string Reason);

/// <summary><see cref="BatchId"/> is null when nothing could be listed; <see cref="Skipped"/> says why each candidate was left out.</summary>
public sealed record PrepareArchiveResult(int? BatchId, int Entries, IReadOnlyList<ArchiveSkip> Skipped, string? Message = null)
{
    public bool Prepared => BatchId is not null;
}
