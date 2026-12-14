namespace Sop.Application.Commands.PublishReviewedSops;

/// <summary>One SOP the go/no-go screen showed as ready: the review evidence it showed.</summary>
public sealed record PublishItem(int SopId, string ReviewedHash, int ReviewedPageVersion);

/// <summary>
/// The go-live Publish (§6.1, D17): every SOP in <see cref="Items"/> becomes Official, with
/// official version 1 equal to its reviewed page version; every other unpublished import must be
/// named in <see cref="HeldBack"/> (Jennifer's go/no-go decision). All or nothing, in one
/// transaction, and it closes the migration. If anything changed since the go/no-go screen was
/// read, nothing is published and the changes are returned. <see cref="OperationId"/> makes a
/// retried request return the same result instead of failing.
/// </summary>
public sealed record PublishReviewedSopsCommand(
    string OperationId, IReadOnlyList<PublishItem> Items, IReadOnlyCollection<int> HeldBack, string? PublishedBy);

public enum PublishOutcome
{
    Published,

    /// <summary>This request was already carried out (a retry); nothing more was done.</summary>
    AlreadyPublished,

    /// <summary>Something no longer matches the go/no-go screen; nothing was published.</summary>
    ReadinessChanged,

    /// <summary>The migration was already closed by another Publish.</summary>
    Refused,
}

public sealed record PublishResult(
    PublishOutcome Outcome,
    IReadOnlyList<int> Published,
    IReadOnlyList<int> HeldBack,
    IReadOnlyList<(int SopId, string Reason)> Problems,
    string? Message = null)
{
    public bool Succeeded => Outcome is PublishOutcome.Published or PublishOutcome.AlreadyPublished;
}
