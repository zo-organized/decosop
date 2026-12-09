using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands;

/// <summary>
/// The shared steps of Incorporate and Decline (§6.6, Appendix A 4.12–4.13): the Word file must
/// still be the revision the reviewer looked at, the SOP must be Official with an unresolved
/// changed original, and a retried request returns its first result instead of deciding twice.
/// </summary>
internal static class SourceChangeResolving
{
    public const string NoChangeToResolve = "This SOP has no changed Word original waiting for a decision.";
    public const string WordChangedAgain = "The Word file changed again since you looked at it. Open it again and compare.";

    /// <summary>Hashes the Word file (before any write scope). Null when it is the observed revision; otherwise the refusal.</summary>
    public static async Task<SopResult?> CheckObservedAsync(ISopReader reader, ISourceFileCatalog catalog, int sopId,
        string observedWordHash, CancellationToken ct)
    {
        var sop = await reader.GetByIdAsync(sopId, ct);
        if (sop is null) return SopResult.NotFound("That SOP no longer exists.");
        var seen = await SourceChecks.ObserveAsync(catalog, sop, ct);
        if (!seen.Readable) return SopResult.SourceFailed(seen.Problem, sopId);
        return seen.Matches(observedWordHash) ? null : SopResult.Stale(WordChangedAgain, sopId);
    }

    /// <summary>
    /// Inside the scope, after <see cref="SopRecord.Reconciled"/>: a pending archive entry that expects
    /// an older fingerprint is superseded in the same transaction, so a new batch can list the SOP
    /// and the stale entry can never be confirmed (archive verification plan, 4.12-4.13).
    /// </summary>
    public static async Task SupersedeStaleArchiveEntryAsync(ISopWriteScope scope, SopRecord sop, string how, DateTime now, CancellationToken ct)
    {
        if (await scope.Sops.GetPendingArchiveEntryAsync(sop.SopId, ct) is not { } entry) return;
        if (SopRecord.SameHash(entry.ExpectedHash, sop.ArchiveCheckHash)) return;
        entry.Supersede(now, $"The Word file changed after this batch was prepared; the change was {how}. Prepare a new batch.");
        await scope.Sops.UpdateArchiveEntryAsync(entry, ct);
    }

    /// <summary>Inside the scope: the SOP, or the result to return (a retry's, or a refusal).</summary>
    public static async Task<(SopRecord? Sop, SopResult? Result)> LoadAsync(ISopWriteScope scope, int sopId, string operationId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(operationId)) throw new ArgumentException("An operation ID is required.", nameof(operationId));
        if (await scope.Sops.GetResolutionByOperationAsync(operationId, ct) is { } done)
            return (null, done.SopId == sopId ? SopResult.Ok(null, sopId) : SopResult.Refused("That request was for another SOP.", sopId));
        var sop = await scope.Sops.GetByIdAsync(sopId, ct);
        if (sop is null) return (null, SopResult.NotFound("That SOP no longer exists."));
        if (sop.State != SopState.Official || sop.Exception != SourceProblem.Changed)
            return (null, SopResult.Refused(NoChangeToResolve, sopId));
        return (sop, null);
    }
}
