using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Queries.GetReviewImports;

public sealed class GetReviewImportsQueryHandler(ISopReader reader, ISopPageDirectory pages)
    : IQueryHandler<GetReviewImportsQuery, ReviewImports>
{
    public async Task<ReviewImports> HandleAsync(GetReviewImportsQuery query, CancellationToken ct = default)
    {
        var sops = await reader.GetByStatesAsync([SopState.Imported, SopState.Flagged, SopState.Reviewed], ct);
        var closure = await reader.GetMigrationClosureAsync(ct);
        var members = closure is null ? new Dictionary<int, MigrationOutcome>()
            : (await reader.GetMigrationMembersAsync(ct)).ToDictionary(m => m.SopId, m => m.Outcome);
        var facts = await pages.GetFactsAsync(sops.Select(s => s.PageId).ToList(), ct);

        var rows = sops
            .Where(s => facts.TryGetValue(s.PageId, out var f) && !f.Deleted)
            .Select(s =>
            {
                var f = facts[s.PageId];
                return new ReviewImportRow(SopInfo.From(s), f.Title, f.SectionId, f.SectionPath, f.Version,
                    members.TryGetValue(s.SopId, out var o) ? o : null);
            })
            .ToList();
        return new ReviewImports(closure?.ClosedAt, rows);
    }
}
