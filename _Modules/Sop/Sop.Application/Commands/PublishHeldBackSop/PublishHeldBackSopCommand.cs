namespace Sop.Application.Commands.PublishHeldBackSop;

/// <summary>
/// After go-live: publish one named holdback on its own (§6.1), with the same checks as the
/// go-live Publish. <see cref="ExpectedReviewedHash"/> and <see cref="ExpectedPageVersion"/> are
/// the review evidence the screen showed. A retry of a finished publish returns Ok.
/// </summary>
public sealed record PublishHeldBackSopCommand(int SopId, string ExpectedReviewedHash, int ExpectedPageVersion, string? PublishedBy);
