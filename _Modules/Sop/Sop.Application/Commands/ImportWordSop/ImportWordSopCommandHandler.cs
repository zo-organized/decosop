using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.ImportWordSop;

public sealed class ImportWordSopCommandHandler(ISopUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<ImportWordSopCommand, SopResult>
{
    public async Task<SopResult> HandleAsync(ImportWordSopCommand command, CancellationToken ct = default)
    {
        await using var scope = await uow.BeginAsync(ct);
        var page = await scope.Pages.CreatePageAsync(command.SectionId, command.Title, command.Html,
            savedBy: "Word import", command.CreatedAt, ct);
        var sop = SopRecord.ImportFromWord(page.PageId, command.SourceRelativePath, command.SourceCatalogId,
            command.SourceHash, command.SourceSize, command.SourceModifiedAt, clock.GetUtcNow().UtcDateTime);
        await scope.Sops.AddAsync(sop, ct);
        await scope.CommitAsync(ct);
        return SopResult.Ok(page, sop.SopId);
    }
}
