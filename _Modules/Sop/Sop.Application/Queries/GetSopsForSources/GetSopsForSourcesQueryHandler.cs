using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Queries.GetSopsForSources;

public sealed class GetSopsForSourcesQueryHandler(ISopReader reader)
    : IQueryHandler<GetSopsForSourcesQuery, IReadOnlyDictionary<int, SopInfo>>
{
    public async Task<IReadOnlyDictionary<int, SopInfo>> HandleAsync(GetSopsForSourcesQuery query, CancellationToken ct = default)
    {
        if (query.SourceCatalogIds.Count == 0) return new Dictionary<int, SopInfo>();
        var sops = await reader.GetBySourceCatalogIdsAsync(query.SourceCatalogIds, ct);
        return sops.Where(s => s.SourceCatalogId is not null)
            .GroupBy(s => s.SourceCatalogId!.Value)
            .ToDictionary(g => g.Key, g => SopInfo.From(g
                .OrderBy(s => s.State == SopState.Retired)
                .ThenByDescending(s => s.SopId)
                .First()));
    }
}
