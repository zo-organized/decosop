using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands;

/// <summary>
/// Marking one SOP reviewed (D17), shared by the single and section-wide commands. The Word file
/// is hashed before the write lock; inside it the record, the page version and the hash are
/// compared again, so a review always records exactly what was checked.
/// </summary>
internal sealed class SopReviewing(ISopUnitOfWork uow, ISopReader reader, ISourceFileCatalog catalog, TimeProvider clock)
{
    /// <param name="expectedPageVersion">The page version the reviewer had on screen.</param>
    /// <param name="expectedWordHash">The Word fingerprint the reviewer had on screen (the converted one), or null to take the record's.</param>
    public async Task<SopResult> ReviewAsync(int sopId, int expectedPageVersion, string? expectedWordHash, string? reviewedBy,
        bool allowFlagged, CancellationToken ct)
    {
        var before = await reader.GetByIdAsync(sopId, ct);
        if (before is null) return SopResult.NotFound("That SOP no longer exists.");
        var seen = await SourceChecks.ObserveAsync(catalog, before, ct);

        await using var scope = await uow.BeginAsync(ct);
        var sop = await scope.Sops.GetByIdAsync(sopId, ct);
        if (sop is null) return SopResult.NotFound("That SOP no longer exists.");
        if (await PhaseRefusalAsync(scope, sop, ct) is { } phase) return phase;
        if (!sop.CanMarkReviewed) return SopResult.Refused(StateRefusal(sop), sopId);
        if (sop.State == SopState.Flagged && !allowFlagged)
            return SopResult.Refused("Flagged SOPs are reviewed one at a time.", sopId);

        var page = await scope.Pages.GetPageAsync(sop.PageId, ct);
        if (page is null) return SopResult.NotFound("This SOP's page no longer exists.");
        if (page.Version != expectedPageVersion) return SopResult.Stale(SopMessages.PageChanged, sopId);

        var converted = sop.CurrentConvertedHash;
        if (expectedWordHash is not null && !SopRecord.SameHash(expectedWordHash, converted))
            return SopResult.Stale(SopMessages.WordChangedSinceShown, sopId);

        // Already reviewed against exactly this: nothing to do (a retried click).
        if (sop.ReviewHolds(seen.Hash, page.Version)) return SopResult.Ok(page, sopId);

        var now = clock.GetUtcNow().UtcDateTime;
        var problem = SourceChecks.ProblemAgainst(seen, converted);
        if (problem != SourceProblem.None)
        {
            sop.RecordSourceProblem(problem, now);
            await scope.Sops.UpdateAsync(sop, ct);
            var closed = await scope.Sops.GetMigrationClosureAsync(ct) is not null;   // then this is a holdback: re-import, not the importer
            await scope.CommitAsync(ct);
            return problem == SourceProblem.Changed
                ? new SopResult(SopOutcome.SourceCheckFailed, closed ? SopMessages.HeldBackWordChanged : SopMessages.WordChangedSinceConversion,
                    SopId: sopId, Problem: problem)
                : SopResult.SourceFailed(problem, sopId);
        }

        sop.MarkReviewed(seen.Hash!, page.Version, now, reviewedBy);
        await scope.Sops.UpdateAsync(sop, ct);
        await scope.CommitAsync(ct);
        return SopResult.Ok(page, sopId);
    }

    /// <summary>Before go-live any unpublished import may be reviewed; after it, only a named holdback (§6.1).</summary>
    internal static async Task<SopResult?> PhaseRefusalAsync(ISopWriteScope scope, SopRecord sop, CancellationToken ct)
    {
        if (await scope.Sops.GetMigrationClosureAsync(ct) is null) return null;
        var member = await scope.Sops.GetMigrationMemberAsync(sop.SopId, ct);
        return member?.Outcome == MigrationOutcome.HeldBack ? null : SopResult.Refused(SopMessages.MigrationClosed, sop.SopId);
    }

    internal static string StateRefusal(SopRecord sop) => sop.State switch
    {
        SopState.NotSop => SopMessages.NotSop,
        SopState.Retired => SopMessages.Retired,
        SopState.Official => "This SOP is already official.",
        _ => $"An SOP that is {sop.State} cannot be marked reviewed.",
    };
}
