namespace Sop.Application.Commands.MarkSopsReviewedInSection;

/// <summary>
/// Mark the Imported SOPs of a section reviewed at once (§6.1), before go-live only.
/// <see cref="Manifest"/> is what the reviewer saw: each SOP's page version. Flagged SOPs and
/// SOPs whose Word file fails the hash check are skipped and reviewed one by one; an SOP that
/// was not on the screen is never reviewed by this command.
/// </summary>
public sealed record MarkSopsReviewedInSectionCommand(
    int SectionId, bool IncludeSubsections, IReadOnlyDictionary<int, int> Manifest, string? ReviewedBy);

public sealed record SectionReviewResult(
    IReadOnlyList<int> Reviewed,
    IReadOnlyList<int> SkippedFlagged,
    IReadOnlyList<(int SopId, string Reason)> NotReviewed,
    string? Refusal = null);
