using Sop.Domain;

namespace Sop.Application.Queries;

/// <summary>An SOP record as screens see it (read-only copy).</summary>
public sealed record SopInfo(
    int SopId, int PageId, SopOrigin Origin, SopState State,
    string? SourceRelativePath, int? SourceCatalogId, long? SourceSize, DateTime? SourceModifiedAt,
    DateTime? ImportedAt, DateTime? AcceptedAt, string? AcceptedBy,
    DateTime? FlaggedAt, string? FlaggedBy, DateTime? RetiredAt, string? RetiredBy,
    int? OfficialVersionId, SourceProblem Exception, DateTime? ExceptionAt)
{
    public string? SourceHash { get; init; }
    public string? ConvertedHash { get; init; }
    public string? ReviewedHash { get; init; }
    public int? ReviewedPageVersion { get; init; }
    public DateTime? ReviewedAt { get; init; }
    public string? ReviewedBy { get; init; }
    public string? ReconciledHash { get; init; }
    public string? FlagReason { get; init; }
    public DateTime? NotSopAt { get; init; }
    public string? NotSopBy { get; init; }
    public string? ArchivedPath { get; init; }
    public DateTime? ArchivedAt { get; init; }
    public int? ArchiveBatch { get; init; }

    /// <summary>Not yet published: Imported, Flagged or Reviewed. Staff read its Word original.</summary>
    public bool IsWorkingCopy => State is SopState.Imported or SopState.Flagged or SopState.Reviewed;

    public static SopInfo From(SopRecord s) => new(
        s.SopId, s.PageId, s.Origin, s.State,
        s.SourceRelativePath, s.SourceCatalogId, s.SourceSize, s.SourceModifiedAt,
        s.ImportedAt, s.AcceptedAt, s.AcceptedBy, s.FlaggedAt, s.FlaggedBy, s.RetiredAt, s.RetiredBy,
        s.OfficialVersionId, s.Exception, s.ExceptionAt)
    {
        SourceHash = s.SourceHash,
        ConvertedHash = s.CurrentConvertedHash,
        ReviewedHash = s.ReviewedHash,
        ReviewedPageVersion = s.ReviewedPageVersion,
        ReviewedAt = s.ReviewedAt,
        ReviewedBy = s.ReviewedBy,
        ReconciledHash = s.ReconciledHash,
        FlagReason = s.FlagReason,
        NotSopAt = s.NotSopAt,
        NotSopBy = s.NotSopBy,
        ArchivedPath = s.ArchivedPath,
        ArchivedAt = s.ArchivedAt,
        ArchiveBatch = s.ArchiveBatch,
    };
}

/// <summary>An official version without its content, for history lists.</summary>
public sealed record OfficialVersionInfo(
    int OfficialVersionId, int SopId, int Number, int PageVersion, string Title,
    DateTime CreatedAt, string? SavedBy, string? MadeOfficialBy, OfficialVersionReason Reason)
{
    public static OfficialVersionInfo From(OfficialVersion v) => new(
        v.OfficialVersionId, v.SopId, v.Number, v.PageVersion, v.Title, v.CreatedAt, v.SavedBy, v.MadeOfficialBy, v.Reason);
}
