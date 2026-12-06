using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.RetireSop;

public sealed class RetireSopCommandHandler(ISopUnitOfWork uow, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<RetireSopCommand, SopResult>
{
    public async Task<SopResult> HandleAsync(RetireSopCommand command, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        int sopId;
        await using (var scope = await uow.BeginAsync(ct))
        {
            var sop = await scope.Sops.GetByPageIdAsync(command.PageId, ct);
            if (sop is { State: SopState.Retired }) return SopResult.Ok(sopId: sop.SopId);

            if (await scope.Pages.GetPageAsync(command.PageId, ct) is null)
                return SopResult.NotFound("This page no longer exists.");

            if (sop is null)
            {
                sop = SopRecord.RetirePrePilot(command.PageId, now, command.RetiredBy);
                await scope.Sops.AddAsync(sop, ct);
            }
            else
            {
                sop.Retire(now, command.RetiredBy);
                await scope.Sops.UpdateAsync(sop, ct);
            }
            await scope.Pages.DeletePageAsync(command.PageId, ct);
            await scope.CommitAsync(ct);
            sopId = sop.SopId;
        }
        await notifier.SopPagesChangedAsync();
        return SopResult.Ok(sopId: sopId);
    }
}
