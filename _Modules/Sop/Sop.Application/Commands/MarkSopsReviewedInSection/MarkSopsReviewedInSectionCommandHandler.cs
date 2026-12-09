using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.MarkSopsReviewedInSection;

public sealed class MarkSopsReviewedInSectionCommandHandler(
    ISopUnitOfWork uow, ISopReader reader, ISopPageDirectory pages, ISourceFileCatalog catalog, TimeProvider clock)
    : ICommandHandler<MarkSopsReviewedInSectionCommand, SectionReviewResult>
{
    public async Task<SectionReviewResult> HandleAsync(MarkSopsReviewedInSectionCommand command, CancellationToken ct = default)
    {
        if (await reader.GetMigrationClosureAsync(ct) is not null)
            return new([], [], [], SopMessages.MigrationClosed);

        var pageIds = await pages.GetPageIdsInSectionAsync(command.SectionId, command.IncludeSubsections, ct);
        var sops = await reader.GetByPageIdsAsync(pageIds, ct);

        var reviewed = new List<int>();
        var flagged = new List<int>();
        var notReviewed = new List<(int, string)>();
        var reviewing = new SopReviewing(uow, reader, catalog, clock);

        // One short transaction per SOP: a changed original never holds up the rest of the section,
        // and each review commits on its own (a retry reviews only what is left).
        foreach (var sop in sops.OrderBy(s => s.SopId))
        {
            if (sop.State == SopState.Flagged) { flagged.Add(sop.SopId); continue; }
            if (sop.State != SopState.Imported) continue;
            if (!command.Manifest.TryGetValue(sop.SopId, out var pageVersion))
            {
                notReviewed.Add((sop.SopId, "It was not on the list you reviewed. Refresh and review it."));
                continue;
            }

            var result = await reviewing.ReviewAsync(sop.SopId, pageVersion, null, command.ReviewedBy, allowFlagged: false, ct);
            if (result.Succeeded) reviewed.Add(sop.SopId);
            else notReviewed.Add((sop.SopId, result.Message ?? result.Outcome.ToString()));
        }
        return new SectionReviewResult(reviewed, flagged, notReviewed);
    }
}
