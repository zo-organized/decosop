using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.AcceptImportedSopsInSection;

public sealed class AcceptImportedSopsInSectionCommandHandler(
    ISopUnitOfWork uow, ISopReader reader, ISopPageDirectory pages, ISourceFileCatalog catalog,
    ISopNotifier notifier, TimeProvider clock)
    : ICommandHandler<AcceptImportedSopsInSectionCommand, SectionAcceptanceResult>
{
    public async Task<SectionAcceptanceResult> HandleAsync(AcceptImportedSopsInSectionCommand command, CancellationToken ct = default)
    {
        var pageIds = await pages.GetPageIdsInSectionAsync(command.SectionId, command.IncludeSubsections, ct);
        var sops = await reader.GetByPageIdsAsync(pageIds, ct);

        var accepted = new List<int>();
        var flagged = new List<int>();
        var notAccepted = new List<(int, string)>();
        var acceptance = new SopAcceptance(uow, reader, catalog, clock);

        // One short transaction per SOP: a bad original never holds up the rest of the section.
        foreach (var sop in sops.OrderBy(s => s.SopId))
        {
            if (sop.State == SopState.Flagged) { flagged.Add(sop.SopId); continue; }
            if (sop.State != SopState.Imported) continue;

            var result = await acceptance.AcceptAsync(sop.SopId, command.AcceptedBy, ct);
            if (result.Succeeded) accepted.Add(sop.SopId);
            else notAccepted.Add((sop.SopId, result.Message ?? result.Outcome.ToString()));
        }

        if (accepted.Count > 0 || notAccepted.Count > 0) await notifier.SopPagesChangedAsync();
        return new SectionAcceptanceResult(accepted, flagged, notAccepted);
    }
}
