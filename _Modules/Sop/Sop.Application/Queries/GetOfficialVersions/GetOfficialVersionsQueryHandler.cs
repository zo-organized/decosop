using Core.Application.Messaging;
using Sop.Application.Abstractions;

namespace Sop.Application.Queries.GetOfficialVersions;

public sealed class GetOfficialVersionsQueryHandler(ISopReader reader)
    : IQueryHandler<GetOfficialVersionsQuery, IReadOnlyList<OfficialVersionInfo>>
{
    public async Task<IReadOnlyList<OfficialVersionInfo>> HandleAsync(GetOfficialVersionsQuery query, CancellationToken ct = default)
        => (await reader.GetOfficialVersionsAsync(query.SopId, ct)).Select(OfficialVersionInfo.From).ToList();
}
