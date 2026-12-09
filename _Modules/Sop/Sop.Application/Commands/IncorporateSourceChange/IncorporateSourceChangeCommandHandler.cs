using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.IncorporateSourceChange;

public sealed class IncorporateSourceChangeCommandHandler(
    ISopUnitOfWork uow, ISopReader reader, ISourceFileCatalog catalog, ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<IncorporateSourceChangeCommand, SopResult>
{
    public const string NothingChanged = "The page is unchanged. To keep the official page as it is, decline the Word change instead.";

    public async Task<SopResult> HandleAsync(IncorporateSourceChangeCommand command, CancellationToken ct = default)
    {
        if (await SourceChangeResolving.CheckObservedAsync(reader, catalog, command.SopId, command.ObservedWordHash, ct) is { } refused)
            return refused;

        SopResult saved;
        await using (var scope = await uow.BeginAsync(ct))
        {
            var (sop, result) = await SourceChangeResolving.LoadAsync(scope, command.SopId, command.OperationId, ct);
            if (sop is null) return result!;

            var before = sop.OfficialVersionId;
            var page = await scope.Pages.GetPageAsync(sop.PageId, ct);
            if (page is null) return SopResult.NotFound("This SOP's page no longer exists.");
            if (page.Version != command.ExpectedPageVersion) return SopResult.Stale(SopMessages.PageChanged, sop.SopId);

            var now = clock.GetUtcNow().UtcDateTime;
            saved = await SopPageSaving.SaveAsync(scope, sop, sop.PageId, page.SectionId, command.Title, command.Html,
                command.ExpectedPageVersion, overwrite: false, command.By, OfficialVersionReason.Edited, now, ct);
            if (!saved.Succeeded) return saved;
            if (sop.OfficialVersionId == before || sop.OfficialVersionId is not int versionId)
                return SopResult.Refused(NothingChanged, sop.SopId);   // disposing rolls back

            sop.Reconciled(command.ObservedWordHash, now);
            await scope.Sops.UpdateAsync(sop, ct);
            await scope.Sops.AddResolutionAsync(SourceResolution.Incorporated(sop, command.ObservedWordHash,
                saved.Page!.Version, versionId, now, command.By, command.OperationId), ct);
            await SourceChangeResolving.SupersedeStaleArchiveEntryAsync(scope, sop, "incorporated", now, ct);
            await scope.CommitAsync(ct);   // page, official version, resolution and archive entry together
        }

        await notifier.SopPagesChangedAsync();
        return saved;
    }
}
