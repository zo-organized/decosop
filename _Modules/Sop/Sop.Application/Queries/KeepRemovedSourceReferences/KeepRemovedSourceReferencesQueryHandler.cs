using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Queries.KeepRemovedSourceReferences;

public sealed class KeepRemovedSourceReferencesQueryHandler(ISopReader reader)
    : IQueryHandler<KeepRemovedSourceReferencesQuery, IReadOnlySet<int>>
{
    public async Task<IReadOnlySet<int>> HandleAsync(KeepRemovedSourceReferencesQuery query, CancellationToken ct = default)
    {
        if (query.RemovedCatalogIds.Count == 0) return new HashSet<int>();
        var sops = await reader.GetBySourceCatalogIdsAsync(query.RemovedCatalogIds, ct);
        return sops.Where(s => s.State == SopState.Official && s.SourceCatalogId is not null)
            .Select(s => s.SourceCatalogId!.Value).ToHashSet();
    }
}
