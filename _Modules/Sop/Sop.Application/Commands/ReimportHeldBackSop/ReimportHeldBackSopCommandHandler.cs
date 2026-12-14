using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.ReimportHeldBackSop;

/// <summary>
/// The Word file stays what staff read: this only refreshes the working copy. Any earlier review is
/// cancelled, so the SOP needs an individual review and publish as before.
/// </summary>
public sealed class ReimportHeldBackSopCommandHandler(
    ISopUnitOfWork uow, ISopReader reader, IWordSourceConverter converter, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<ReimportHeldBackSopCommand, SopResult>
{
    public const string OnlyHoldbacks = "Only an SOP named as held back at the go/no-go can be re-imported.";
    public const string Unchanged = "The Word file has not changed since it was last converted, so there is nothing to re-import.";
    public const string NotConverted = "The Word file could not be converted. Open it in Word to check it, then try again.";

    public async Task<SopResult> HandleAsync(ReimportHeldBackSopCommand command, CancellationToken ct = default)
    {
        // Refused before the file is read or converted; checked again inside the scope.
        var before = await reader.GetByIdAsync(command.SopId, ct);
        if (before is null) return SopResult.NotFound("That SOP no longer exists.");
        var member = (await reader.GetMigrationMembersAsync(ct)).FirstOrDefault(m => m.SopId == before.SopId);
        if (Refusal(before, await reader.GetMigrationClosureAsync(ct), member) is { } early) return early;
        if (before.SourceCatalogId is not int catalogId) return SopResult.SourceFailed(SourceProblem.NotInCatalog, before.SopId);

        var conversion = await converter.ConvertAsync(catalogId, ct);
        if (conversion.Source.Status == SourceFileStatus.Missing) return SopResult.SourceFailed(SourceProblem.Missing, before.SopId);
        if (conversion.Source.Sha256 is not { } hash) return SopResult.SourceFailed(SourceProblem.Unreadable, before.SopId);
        if (conversion.Html is not { } html) return SopResult.Refused(NotConverted, before.SopId);

        SopPage page;
        await using (var scope = await uow.BeginAsync(ct))
        {
            var sop = await scope.Sops.GetByIdAsync(command.SopId, ct);
            if (sop is null) return SopResult.NotFound("That SOP no longer exists.");
            if (Refusal(sop, await scope.Sops.GetMigrationClosureAsync(ct), await scope.Sops.GetMigrationMemberAsync(sop.SopId, ct)) is { } refused)
                return refused;

            var current = await scope.Pages.GetPageAsync(sop.PageId, ct);
            if (current is null) return SopResult.NotFound("This SOP's page no longer exists.");
            if (SopRecord.SameHash(sop.CurrentConvertedHash, hash)) return new SopResult(SopOutcome.Ok, Unchanged, current, sop.SopId);
            if (!SopRecord.SameHash(sop.CurrentConvertedHash, command.ExpectedConvertedHash) || current.Version != command.ExpectedPageVersion)
                return SopResult.Stale(SopMessages.PageChanged, sop.SopId);

            var saved = await SopReconverting.ReconvertAsync(scope, sop, current, html, hash, clock.GetUtcNow().UtcDateTime, command.ReimportedBy, ct);
            if (saved.Status != PageSaveStatus.Saved) return SopResult.Stale(SopMessages.PageChanged, sop.SopId);
            page = saved.Page!;
            await scope.CommitAsync(ct);
        }
        await notifier.SopPagesChangedAsync();
        return SopResult.Ok(page, command.SopId);
    }

    private static SopResult? Refusal(SopRecord sop, MigrationClosure? closure, MigrationMember? member)
    {
        if (closure is null) return SopResult.Refused(SopMessages.MigrationOpen, sop.SopId);
        if (member?.Outcome != MigrationOutcome.HeldBack) return SopResult.Refused(OnlyHoldbacks, sop.SopId);
        return sop.IsWorkingCopy ? null : SopResult.Refused(sop.State == SopState.Retired ? SopMessages.Retired : SopMessages.NotSop, sop.SopId);
    }
}
