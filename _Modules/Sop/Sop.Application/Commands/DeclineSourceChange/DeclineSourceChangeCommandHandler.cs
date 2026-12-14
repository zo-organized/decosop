using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.DeclineSourceChange;

public sealed class DeclineSourceChangeCommandHandler(
    ISopUnitOfWork uow, ISopReader reader, ISourceFileCatalog catalog, TimeProvider clock)
    : ICommandHandler<DeclineSourceChangeCommand, SopResult>
{
    public const string ReasonRequired = "Say why the Word change is declined.";

    public async Task<SopResult> HandleAsync(DeclineSourceChangeCommand command, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(command.Reason)) return SopResult.Refused(ReasonRequired, command.SopId);
        if (await SourceChangeResolving.CheckObservedAsync(reader, catalog, command.SopId, command.ObservedWordHash, ct) is { } refused)
            return refused;

        await using var scope = await uow.BeginAsync(ct);
        var (sop, result) = await SourceChangeResolving.LoadAsync(scope, command.SopId, command.OperationId, ct);
        if (sop is null) return result!;

        var page = await scope.Pages.GetPageAsync(sop.PageId, ct);
        if (page is null) return SopResult.NotFound("This SOP's page no longer exists.");
        if (page.Version != command.ExpectedPageVersion) return SopResult.Stale(SopMessages.PageChanged, sop.SopId);

        var now = clock.GetUtcNow().UtcDateTime;
        sop.Reconciled(command.ObservedWordHash, now);
        await scope.Sops.UpdateAsync(sop, ct);
        await scope.Sops.AddResolutionAsync(SourceResolution.Declined(sop, command.ObservedWordHash, page.Version,
            command.Reason, now, command.By, command.OperationId), ct);
        await SourceChangeResolving.SupersedeStaleArchiveEntryAsync(scope, sop, "declined", now, ct);
        await scope.CommitAsync(ct);   // decision, reconciled hash and archive entry together
        return SopResult.Ok(page, sop.SopId);
    }
}
