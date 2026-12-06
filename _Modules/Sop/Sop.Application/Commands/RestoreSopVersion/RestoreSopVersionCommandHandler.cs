using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.RestoreSopVersion;

public sealed class RestoreSopVersionCommandHandler(ISopUnitOfWork uow, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<RestoreSopVersionCommand, SopResult>
{
    public async Task<SopResult> HandleAsync(RestoreSopVersionCommand command, CancellationToken ct = default)
    {
        SopResult result;
        await using (var scope = await uow.BeginAsync(ct))
        {
            var sop = await scope.Sops.GetByPageIdAsync(command.PageId, ct);
            if (sop is null && await scope.Pages.GetPageAsync(command.PageId, ct) is null)
                return SopResult.NotFound("This page no longer exists.");
            if (SopPageSaving.Refusal(sop) is { } refused) return refused;

            var page = await scope.Pages.GetPageAsync(command.PageId, ct);
            var version = await scope.Pages.GetVersionAsync(command.PageId, command.VersionId, ct);
            if (page is null || version is null) return SopResult.NotFound("That version could not be found.");

            // Restoring is a deliberate choice over whatever is current, so it never conflicts.
            result = await SopPageSaving.SaveAsync(scope, sop!, page.PageId, page.SectionId, version.Title, version.Html,
                page.Version, overwrite: true, command.SavedBy, OfficialVersionReason.Restored,
                clock.GetUtcNow().UtcDateTime, ct);
            if (!result.Succeeded) return result;
            await scope.CommitAsync(ct);
        }
        await notifier.SopPagesChangedAsync();
        return result;
    }
}
