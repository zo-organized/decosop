using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.ImportWordSop;

public sealed class ImportWordSopCommandHandler(ISopUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<ImportWordSopCommand, SopResult>
{
    public const string ImportClosed =
        "Go-live has happened: Word SOPs are no longer imported. Create the SOP in the Binder instead (New page, or Import Word document).";

    public async Task<SopResult> HandleAsync(ImportWordSopCommand command, CancellationToken ct = default)
    {
        await using var scope = await uow.BeginAsync(ct);
        // After go-live the importer is closed for SOPs (§6.7): new SOPs come from the Binder.
        if (await scope.Sops.GetMigrationClosureAsync(ct) is not null) return SopResult.Refused(ImportClosed);
        // One SOP per Word file: a source that already has a record is never imported again
        // (re-runs go through RecheckWordSource instead). Titles do not matter.
        if (await scope.Sops.GetBySourcePathAsync(command.SourceRelativePath, ct) is { } existing)
            return SopResult.Refused("This Word file has already been imported.", existing.SopId);
        var page = await scope.Pages.CreatePageAsync(command.SectionId, command.Title, command.Html,
            savedBy: "Word import", command.CreatedAt, ct);
        var sop = SopRecord.ImportFromWord(page.PageId, command.SourceRelativePath, command.SourceCatalogId,
            command.SourceHash, command.SourceSize, command.SourceModifiedAt, clock.GetUtcNow().UtcDateTime);
        await scope.Sops.AddAsync(sop, ct);
        await scope.CommitAsync(ct);
        return SopResult.Ok(page, sop.SopId);
    }
}
