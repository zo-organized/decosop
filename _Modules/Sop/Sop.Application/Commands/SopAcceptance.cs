using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands;

/// <summary>Acceptance of one imported SOP, shared by single and section-wide acceptance.</summary>
internal sealed class SopAcceptance(ISopUnitOfWork uow, ISopReader reader, ISourceFileCatalog catalog, TimeProvider clock)
{
    /// <summary>
    /// Confirms the Word original (content hash, read before any lock is taken), then in one
    /// transaction re-checks the SOP's state and either makes it Official with an Accepted
    /// official version, or records why not. Does not notify.
    /// </summary>
    public async Task<SopResult> AcceptAsync(int sopId, string? acceptedBy, CancellationToken ct)
    {
        var before = await reader.GetByIdAsync(sopId, ct);
        if (before is null) return SopResult.NotFound("That SOP no longer exists.");
        if (before.State == SopState.Official) return SopResult.Ok(sopId: sopId);
        if (!before.CanAccept) return SopResult.Refused($"An SOP that is {before.State} cannot be accepted.", sopId);

        var problem = await CheckSourceAsync(before, ct);

        await using var scope = await uow.BeginAsync(ct);
        var sop = await scope.Sops.GetByIdAsync(sopId, ct);
        if (sop is null) return SopResult.NotFound("That SOP no longer exists.");
        if (sop.State == SopState.Official) return SopResult.Ok(sopId: sopId);
        if (!sop.CanAccept) return SopResult.Refused($"An SOP that is {sop.State} cannot be accepted.", sopId);
        if (sop.SourceHash != before.SourceHash || sop.SourceCatalogId != before.SourceCatalogId)
            return SopResult.Refused("This SOP's source changed while it was being checked. Try again.", sopId);

        var now = clock.GetUtcNow().UtcDateTime;
        if (problem != SourceProblem.None)
        {
            sop.RecordSourceProblem(problem, now);
            await scope.Sops.UpdateAsync(sop, ct);
            await scope.CommitAsync(ct);
            return new SopResult(SopOutcome.SourceCheckFailed, SopMessages.Problem(problem), SopId: sopId, Problem: problem);
        }

        var page = await scope.Pages.GetPageAsync(sop.PageId, ct);
        if (page is null) return SopResult.NotFound("This SOP's page no longer exists.");

        sop.Accept(now, acceptedBy);
        await scope.Sops.UpdateAsync(sop, ct);
        var number = await scope.Sops.NextOfficialNumberAsync(sop.SopId, ct);
        var version = OfficialVersion.Record(sop, number, page.Version, page.Title, page.Html,
            now, page.SavedBy, acceptedBy, OfficialVersionReason.Accepted);
        await scope.Sops.AddOfficialVersionAsync(version, ct);
        sop.PointToOfficialVersion(version);
        await scope.Sops.UpdateAsync(sop, ct);
        await scope.CommitAsync(ct);
        return SopResult.Ok(page, sopId);
    }

    /// <summary>The content hash decides (§6.6); size and modified time are never consulted.</summary>
    private async Task<SourceProblem> CheckSourceAsync(SopRecord sop, CancellationToken ct)
    {
        if (sop.SourceCatalogId is not int catalogId) return SourceProblem.NotInCatalog;
        SourceFileHash hash;
        try { hash = await catalog.HashAsync(catalogId, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return SourceProblem.Unreadable; }
        return hash.Status switch
        {
            SourceFileStatus.Missing => SourceProblem.Missing,
            SourceFileStatus.Unreadable => SourceProblem.Unreadable,
            _ => string.Equals(hash.Sha256, sop.SourceHash, StringComparison.OrdinalIgnoreCase)
                ? SourceProblem.None : SourceProblem.Changed,
        };
    }
}
