using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Queries.GetChangesSinceSwitch;

public sealed class GetChangesSinceSwitchQueryHandler(ISopReader reader, ISopPageDirectory pages)
    : IQueryHandler<GetChangesSinceSwitchQuery, ChangesSinceSwitch>
{
    public async Task<ChangesSinceSwitch> HandleAsync(GetChangesSinceSwitchQuery query, CancellationToken ct = default)
    {
        var switchedAt = (await reader.GetMigrationClosureAsync(ct))?.ClosedAt;
        if (switchedAt is not DateTime since) return new(null, []);

        var stamps = (await reader.GetOfficialVersionStampsAsync(ct)).ToLookup(v => v.SopId);
        var sops = await reader.GetAllAsync(ct);
        var facts = await pages.GetFactsAsync(sops.Select(s => s.PageId).ToList(), ct);

        var rows = new List<SopChangeRow>();
        foreach (var sop in sops)
        {
            var versions = stamps[sop.SopId].OrderBy(v => v.Number).ToList();
            var after = versions.Where(v => v.CreatedAt > since).ToList();
            ChangeKind? kind = sop switch
            {
                { State: SopState.Retired } when sop.AcceptedAt is not null && sop.RetiredAt > since => ChangeKind.Retired,
                { State: SopState.Official, Origin: SopOrigin.BinderOnly } when sop.AcceptedAt > since => ChangeKind.NewInBinder,
                { State: SopState.Official } when after.Any(v => v.Number > 1) => ChangeKind.Edited,
                _ => null,
            };
            if (kind is null || (query.Kind is { } wanted && wanted != kind)) continue;

            var fact = facts.GetValueOrDefault(sop.PageId);
            var section = fact?.SectionPath ?? "";
            if (!string.IsNullOrWhiteSpace(query.SectionContains) && !section.Contains(query.SectionContains.Trim(), StringComparison.CurrentCultureIgnoreCase)) continue;
            var last = versions.LastOrDefault();
            rows.Add(new SopChangeRow(sop.SopId, fact?.Title ?? "(page missing)", section, kind.Value, versions.Count, after.Count,
                last?.CreatedAt, last?.SavedBy, sop.RetiredAt, sop.RetiredBy,
                sop.Origin == SopOrigin.WordImport ? sop.SourceRelativePath : null, sop.ArchivedPath));
        }

        return new(since, rows
            .OrderBy(r => r.Kind)
            .ThenBy(r => r.Section, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.SopId)
            .ToList());
    }
}
