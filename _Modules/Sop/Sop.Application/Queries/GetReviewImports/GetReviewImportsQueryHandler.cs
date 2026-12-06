using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Queries.GetReviewImports;

public sealed class GetReviewImportsQueryHandler(ISopReader reader)
    : IQueryHandler<GetReviewImportsQuery, IReadOnlyList<SopInfo>>
{
    public async Task<IReadOnlyList<SopInfo>> HandleAsync(GetReviewImportsQuery query, CancellationToken ct = default)
    {
        var sops = await reader.GetByStatesAsync([SopState.Imported, SopState.Flagged], ct);
        return sops.Select(SopInfo.From).ToList();
    }
}
