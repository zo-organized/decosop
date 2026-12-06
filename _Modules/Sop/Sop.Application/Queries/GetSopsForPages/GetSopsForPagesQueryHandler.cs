using Core.Application.Messaging;
using Sop.Application.Abstractions;

namespace Sop.Application.Queries.GetSopsForPages;

public sealed class GetSopsForPagesQueryHandler(ISopReader reader)
    : IQueryHandler<GetSopsForPagesQuery, IReadOnlyDictionary<int, SopInfo>>
{
    public async Task<IReadOnlyDictionary<int, SopInfo>> HandleAsync(GetSopsForPagesQuery query, CancellationToken ct = default)
    {
        if (query.PageIds.Count == 0) return new Dictionary<int, SopInfo>();
        var sops = await reader.GetByPageIdsAsync(query.PageIds, ct);
        return sops.ToDictionary(s => s.PageId, SopInfo.From);
    }
}
