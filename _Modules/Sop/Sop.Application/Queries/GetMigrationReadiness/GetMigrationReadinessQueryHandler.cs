using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Application.Commands;
using Sop.Domain;

namespace Sop.Application.Queries.GetMigrationReadiness;

public sealed class GetMigrationReadinessQueryHandler(
    ISopReader reader, ISopPageDirectory pages, ISourceFileCatalog catalog, TimeProvider clock)
    : IQueryHandler<GetMigrationReadinessQuery, MigrationReadiness>
{
    public async Task<MigrationReadiness> HandleAsync(GetMigrationReadinessQuery query, CancellationToken ct = default)
    {
        var all = (await reader.GetAllAsync(ct)).Where(s => s.Origin == SopOrigin.WordImport).ToList();
        var closure = await reader.GetMigrationClosureAsync(ct);
        var members = (await reader.GetMigrationMembersAsync(ct)).ToDictionary(m => m.SopId, m => m.Outcome);
        var waiting = all.Where(s => s.State is SopState.Imported or SopState.Flagged or SopState.Reviewed).ToList();
        var facts = await pages.GetFactsAsync(waiting.Select(s => s.PageId).ToList(), ct);

        var rows = new List<ReadinessRow>(waiting.Count);
        foreach (var sop in waiting)
        {
            ct.ThrowIfCancellationRequested();
            var fact = facts.GetValueOrDefault(sop.PageId);
            var (category, reason) = await ClassifyAsync(sop, fact, ct);
            rows.Add(new ReadinessRow(sop.SopId, sop.PageId, fact?.Title ?? "(page missing)", fact?.SectionPath ?? "",
                sop.SourceRelativePath ?? "", category, reason, sop.ReviewedHash, sop.ReviewedPageVersion,
                sop.ReviewedBy, sop.ReviewedAt, members.TryGetValue(sop.SopId, out var o) ? o : null));
        }

        return new MigrationReadiness(clock.GetUtcNow().UtcDateTime, closure?.ClosedAt,
            rows.OrderBy(r => r.Category).ThenBy(r => r.Section, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList(),
            all.Count(s => s.State == SopState.NotSop), all.Count(s => s.State == SopState.Retired && s.AcceptedAt is null),
            all.Count(s => s.State == SopState.Official));
    }

    private async Task<(ReadinessCategory, string?)> ClassifyAsync(SopRecord sop, SopPageFacts? page, CancellationToken ct)
    {
        if (sop.SourceCatalogId is null) return (ReadinessCategory.NotInCatalog, SopMessages.Problem(SourceProblem.NotInCatalog));
        if (sop.State == SopState.Imported) return (ReadinessCategory.NotReviewed, "Not reviewed yet.");
        if (sop.State == SopState.Flagged) return (ReadinessCategory.Flagged, sop.FlagReason ?? "Flagged: fix it, then review it again.");
        if (page is null || page.Deleted) return (ReadinessCategory.PageChanged, "Its page no longer exists.");

        var seen = await SourceChecks.ObserveAsync(catalog, sop, ct);
        if (seen.Problem == SourceProblem.Missing) return (ReadinessCategory.Missing, SopMessages.Problem(SourceProblem.Missing));
        if (!seen.Readable) return (ReadinessCategory.Unreadable, SopMessages.Problem(seen.Problem));
        if (!seen.Matches(sop.ReviewedHash)) return (ReadinessCategory.WordChanged, "The Word original changed after the review.");
        if (page.Version != sop.ReviewedPageVersion) return (ReadinessCategory.PageChanged, "The page changed after the review.");
        return (ReadinessCategory.Ready, null);
    }
}
