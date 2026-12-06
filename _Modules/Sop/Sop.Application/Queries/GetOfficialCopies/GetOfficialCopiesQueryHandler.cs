using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Queries.GetOfficialCopies;

public sealed class GetOfficialCopiesQueryHandler(ISopReader reader)
    : IQueryHandler<GetOfficialCopiesQuery, IReadOnlyDictionary<int, OfficialCopy>>
{
    public async Task<IReadOnlyDictionary<int, OfficialCopy>> HandleAsync(GetOfficialCopiesQuery query, CancellationToken ct = default)
    {
        if (query.SourceCatalogIds.Count == 0) return new Dictionary<int, OfficialCopy>();
        var sops = await reader.GetBySourceCatalogIdsAsync(query.SourceCatalogIds, ct);
        return sops.Where(s => s.State == SopState.Official && s.SourceCatalogId is not null)
            .ToDictionary(s => s.SourceCatalogId!.Value, s => new OfficialCopy(s.SopId, s.PageId, s.SourceCatalogId!.Value));
    }
}
