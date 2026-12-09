using Sop.Domain;

namespace Sop.Application.Queries.GetMigrationReadiness;

/// <summary>
/// The go/no-go screen (§6.1, Appendix A 4.08): every imported SOP not yet published, with what
/// stands in the way of publishing it now. It hashes the Word files to compare them with the
/// review, but writes nothing: no exception is recorded or cleared by reading it. A readiness
/// read never authorises a Publish; the Publish checks everything again.
/// </summary>
public sealed record GetMigrationReadinessQuery;

public enum ReadinessCategory
{
    /// <summary>Reviewed, and the Word file and page are exactly as reviewed.</summary>
    Ready,
    NotReviewed,
    Flagged,
    WordChanged,
    PageChanged,
    Missing,
    Unreadable,
    NotInCatalog,
}

public sealed record ReadinessRow(
    int SopId, int PageId, string Title, string Section, string SourceRelativePath,
    ReadinessCategory Category, string? Reason, string? ReviewedHash, int? ReviewedPageVersion,
    string? ReviewedBy, DateTime? ReviewedAt, MigrationOutcome? GoLive)
{
    public bool IsReady => Category == ReadinessCategory.Ready;
}

/// <summary>
/// <see cref="Rows"/>: the SOPs to decide. <see cref="NotSopCount"/> and <see cref="RetiredCount"/>
/// are excluded from the migration (forms, and Word imports retired before go-live).
/// </summary>
public sealed record MigrationReadiness(
    DateTime ObservedAt, DateTime? MigrationClosedAt, IReadOnlyList<ReadinessRow> Rows,
    int NotSopCount, int RetiredCount, int OfficialCount)
{
    public bool MigrationClosed => MigrationClosedAt is not null;
    public int ReadyCount => Rows.Count(r => r.IsReady);
    public IReadOnlyList<ReadinessRow> Blocked => Rows.Where(r => !r.IsReady).ToList();
}
