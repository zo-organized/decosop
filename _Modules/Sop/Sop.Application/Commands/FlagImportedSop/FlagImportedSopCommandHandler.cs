using Core.Application.Messaging;
using Sop.Application.Abstractions;

namespace Sop.Application.Commands.FlagImportedSop;

public sealed class FlagImportedSopCommandHandler(ISopUnitOfWork uow, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<FlagImportedSopCommand, SopResult>
{
    public async Task<SopResult> HandleAsync(FlagImportedSopCommand command, CancellationToken ct = default)
    {
        await using (var scope = await uow.BeginAsync(ct))
        {
            var sop = await scope.Sops.GetByIdAsync(command.SopId, ct);
            if (sop is null) return SopResult.NotFound("That SOP no longer exists.");
            if (!sop.CanFlag) return SopResult.Refused($"An SOP that is {sop.State} cannot be flagged.", sop.SopId);

            sop.Flag(clock.GetUtcNow().UtcDateTime, command.FlaggedBy);
            await scope.Sops.UpdateAsync(sop, ct);
            await scope.CommitAsync(ct);
        }
        await notifier.SopPagesChangedAsync();
        return SopResult.Ok(sopId: command.SopId);
    }
}
