namespace Sop.Application.Commands.MarkSopReviewed;

/// <summary>
/// Mark one SOP reviewed (D17, §6.1): the reviewer checked the working copy at
/// <see cref="ExpectedPageVersion"/> against the Word file with fingerprint
/// <see cref="ExpectedWordHash"/> (both as the screen showed them). Records the review; nothing
/// changes for staff. Before go-live any unpublished import; after it, only a named holdback.
/// </summary>
public sealed record MarkSopReviewedCommand(int SopId, int ExpectedPageVersion, string ExpectedWordHash, string? ReviewedBy);
