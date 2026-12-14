using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.PublishHeldBackSop;

public sealed class PublishHeldBackSopCommandHandler(
    ISopUnitOfWork uow, ISopReader reader, ISourceFileCatalog catalog, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<PublishHeldBackSopCommand, SopResult>
{
    public async Task<SopResult> HandleAsync(PublishHeldBackSopCommand command, CancellationToken ct = default)
    {
        var before = await reader.GetByIdAsync(command.SopId, ct);
        if (before is null) return SopResult.NotFound("That SOP no longer exists.");
        var seen = await SourceChecks.ObserveAsync(catalog, before, ct);

        SopPage page;
        await using (var scope = await uow.BeginAsync(ct))
        {
            if (await scope.Sops.GetMigrationClosureAsync(ct) is null) return SopResult.Refused(SopMessages.MigrationOpen, command.SopId);
            var sop = await scope.Sops.GetByIdAsync(command.SopId, ct);
            if (sop is null) return SopResult.NotFound("That SOP no longer exists.");
            var member = await scope.Sops.GetMigrationMemberAsync(sop.SopId, ct);
            if (member?.Outcome == MigrationOutcome.HeldBackPublished && sop.State == SopState.Official) return SopResult.Ok(sopId: sop.SopId);
            if (member?.Outcome != MigrationOutcome.HeldBack)
                return SopResult.Refused("Only an SOP named as held back at the go/no-go can be published on its own.", sop.SopId);
            if (sop.State != SopState.Reviewed || !SopRecord.SameHash(sop.ReviewedHash, command.ExpectedReviewedHash)
                || sop.ReviewedPageVersion != command.ExpectedPageVersion)
                return SopResult.Stale("Its review is not the one this screen showed. Refresh and look again.", sop.SopId);

            var current = await scope.Pages.GetPageAsync(sop.PageId, ct);
            if (SopPublishing.Problem(sop, current, seen) is { } problem) return SopResult.Refused(problem, sop.SopId);
            page = current!;

            var now = clock.GetUtcNow().UtcDateTime;
            await SopPublishing.PublishAsync(scope, sop, page, now, command.PublishedBy, ct);
            member.HeldBackSopPublished(now);
            await scope.Sops.UpdateAsync(sop, ct);
            await scope.CommitAsync(ct);
        }
        await notifier.SopPagesChangedAsync();
        return SopResult.Ok(page, command.SopId);
    }
}
