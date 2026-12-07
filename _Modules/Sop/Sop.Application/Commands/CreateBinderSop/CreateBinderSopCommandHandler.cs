using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.CreateBinderSop;

public sealed class CreateBinderSopCommandHandler(ISopUnitOfWork uow, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<CreateBinderSopCommand, SopResult>
{
    public async Task<SopResult> HandleAsync(CreateBinderSopCommand command, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        SopResult result;
        await using (var scope = await uow.BeginAsync(ct))
        {
            var page = await scope.Pages.CreatePageAsync(command.SectionId, command.Title, command.Html, command.SavedBy, now, ct);
            var sop = SopRecord.CreateBinderOnly(page.PageId, now, command.SavedBy);
            await scope.Sops.AddAsync(sop, ct);

            var version = OfficialVersion.Record(sop, 1, page.Version, page.Title, page.Html,
                now, command.SavedBy, command.SavedBy, OfficialVersionReason.Created);
            await scope.Sops.AddOfficialVersionAsync(version, ct);
            sop.PointToOfficialVersion(version);
            await scope.Sops.UpdateAsync(sop, ct);

            await scope.CommitAsync(ct);
            result = SopResult.Ok(page, sop.SopId);
        }
        await notifier.SopPagesChangedAsync();
        return result;
    }
}
