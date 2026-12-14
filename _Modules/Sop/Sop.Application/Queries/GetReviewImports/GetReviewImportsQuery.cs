using Sop.Domain;

namespace Sop.Application.Queries.GetReviewImports;

/// <summary>
/// Everything Review imports lists (§6.1): Imported, Flagged and Reviewed SOPs with their working
/// copy's title, section and version, and the migration phase. Reading it changes nothing.
/// </summary>
public sealed record GetReviewImportsQuery;

/// <summary>One SOP waiting in Review imports.</summary>
public sealed record ReviewImportRow(
    SopInfo Sop, string Title, int? SectionId, string Section, int PageVersion, MigrationOutcome? GoLive)
{
    /// <summary>After go-live, only a named holdback is still here and can be reviewed and published.</summary>
    public bool IsHoldback => GoLive == MigrationOutcome.HeldBack;
}

/// <summary>Review imports' contents. <see cref="MigrationClosedAt"/> is set once go-live has happened.</summary>
public sealed record ReviewImports(DateTime? MigrationClosedAt, IReadOnlyList<ReviewImportRow> Rows)
{
    public bool MigrationClosed => MigrationClosedAt is not null;
}
