using Sop.Application.Commands;
using Sop.Domain;

namespace Sop.Application.Queries.GetWordRevision;

/// <summary>
/// The Word revision an Official SOP's changed original has now (Appendix A 4.12–4.13): what the
/// reviewer compares with the official page, and the fingerprint an Incorporate or Decline then
/// names. Hashes the file; writes nothing.
/// </summary>
public sealed record GetWordRevisionQuery(int SopId);

public sealed record WordRevision(
    int SopId, int PageId, SopState State, SourceProblem Exception, string? SourceRelativePath, int? SourceCatalogId,
    SourceObservation Observed, string? ArchiveCheckHash)
{
    /// <summary>An Official SOP whose Word file changed and is waiting for a decision.</summary>
    public bool NeedsDecision => State == SopState.Official && Exception == SourceProblem.Changed;
}
