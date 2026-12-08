using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Queries.GetRetiredSops;

public sealed class GetRetiredSopsQueryHandler(ISopReader reader)
    : IQueryHandler<GetRetiredSopsQuery, IReadOnlyList<SopInfo>>
{
    public async Task<IReadOnlyList<SopInfo>> HandleAsync(GetRetiredSopsQuery query, CancellationToken ct = default)
        => (await reader.GetByStatesAsync([SopState.Retired], ct)).Select(SopInfo.From).ToList();
}
