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
    public bool IsWorkingCopy => State is SopState.Imported or SopState.Flagged;

    public static SopInfo From(SopRecord s) => new(
        s.SopId, s.PageId, s.Origin, s.State,
        s.SourceRelativePath, s.SourceCatalogId, s.SourceSize, s.SourceModifiedAt,
        s.ImportedAt, s.AcceptedAt, s.AcceptedBy, s.FlaggedAt, s.FlaggedBy, s.RetiredAt, s.RetiredBy,
        s.OfficialVersionId, s.Exception, s.ExceptionAt);
}

/// <summary>An official version without its content, for history lists.</summary>
public sealed record OfficialVersionInfo(
    int OfficialVersionId, int SopId, int Number, int PageVersion, string Title,
    DateTime CreatedAt, string? SavedBy, string? MadeOfficialBy, OfficialVersionReason Reason)
{
    public static OfficialVersionInfo From(OfficialVersion v) => new(
        v.OfficialVersionId, v.SopId, v.Number, v.PageVersion, v.Title, v.CreatedAt, v.SavedBy, v.MadeOfficialBy, v.Reason);
}
