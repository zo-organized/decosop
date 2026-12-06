namespace Sop.Application.Commands.AcceptImportedSopsInSection;

/// <summary>
/// Accept every Imported SOP in a section at once. Flagged SOPs are skipped (they are still
/// being fixed), and any SOP whose original fails the check stays on the exceptions list.
/// </summary>
public sealed record AcceptImportedSopsInSectionCommand(int SectionId, bool IncludeSubsections, string? AcceptedBy);

public sealed record SectionAcceptanceResult(
    IReadOnlyList<int> Accepted,
    IReadOnlyList<int> SkippedFlagged,
    IReadOnlyList<(int SopId, string Reason)> NotAccepted);
