using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.SaveSopPage;

public sealed class SaveSopPageCommandHandler(ISopUnitOfWork uow, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<SaveSopPageCommand, SopResult>
{
    public async Task<SopResult> HandleAsync(SaveSopPageCommand command, CancellationToken ct = default)
    {
        SopResult result;
        await using (var scope = await uow.BeginAsync(ct))
        {
            // Checked inside the transaction, so the state and version cannot change underneath.
            var sop = await scope.Sops.GetByPageIdAsync(command.PageId, ct);
            if (sop is null && await scope.Pages.GetPageAsync(command.PageId, ct) is null)
                return SopResult.NotFound("This page no longer exists.");
            if (SopPageSaving.Refusal(sop) is { } refused) return refused;

            result = await SopPageSaving.SaveAsync(scope, sop!, command.PageId, command.SectionId, command.Title,
                command.Html, command.ExpectedVersion, command.Overwrite, command.SavedBy,
                OfficialVersionReason.Edited, clock.GetUtcNow().UtcDateTime, ct);
            if (!result.Succeeded) return result;   // rolled back on dispose
            await scope.CommitAsync(ct);
        }
        await notifier.SopPagesChangedAsync();
        return result;
    }
}
