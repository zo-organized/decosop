using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.MarkNotSop;

public sealed class MarkNotSopCommandHandler(ISopUnitOfWork uow, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<MarkNotSopCommand, SopResult>
{
    public async Task<SopResult> HandleAsync(MarkNotSopCommand command, CancellationToken ct = default)
    {
        await using (var scope = await uow.BeginAsync(ct))
        {
            var sop = await scope.Sops.GetByIdAsync(command.SopId, ct);
            if (sop is null) return SopResult.NotFound("That SOP no longer exists.");
            if (sop.State == SopState.NotSop) return SopResult.Ok(sopId: sop.SopId);
            if (!sop.IsWorkingCopy)
                return SopResult.Refused(sop.State == SopState.Official
                    ? "This SOP is already official; it can be retired, not marked Not an SOP."
                    : SopReviewing.StateRefusal(sop), sop.SopId);
            if (await SopReviewing.PhaseRefusalAsync(scope, sop, ct) is { } phase) return phase;

            var page = await scope.Pages.GetPageAsync(sop.PageId, ct);
            if (page is not null && page.Version != command.ExpectedPageVersion)
                return SopResult.Stale(SopMessages.PageChanged, sop.SopId);

            // The record and the hidden working copy commit together, or neither does.
            sop.MarkNotSop(clock.GetUtcNow().UtcDateTime, command.By);
            await scope.Sops.UpdateAsync(sop, ct);
            if (page is not null) await scope.Pages.DeletePageAsync(sop.PageId, ct);
            await scope.CommitAsync(ct);
        }
        await notifier.SopPagesChangedAsync();
        return SopResult.Ok(sopId: command.SopId);
    }
}
