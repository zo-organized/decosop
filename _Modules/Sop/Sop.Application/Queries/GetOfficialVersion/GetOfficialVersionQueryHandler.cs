using Core.Application.Messaging;
using Sop.Application.Abstractions;

namespace Sop.Application.Queries.GetOfficialVersion;

public sealed class GetOfficialVersionQueryHandler(ISopReader reader)
    : IQueryHandler<GetOfficialVersionQuery, OfficialVersionContent?>
{
    public async Task<OfficialVersionContent?> HandleAsync(GetOfficialVersionQuery query, CancellationToken ct = default)
        => await reader.GetOfficialVersionAsync(query.OfficialVersionId, ct) is { } v
            ? new OfficialVersionContent(OfficialVersionInfo.From(v), v.Html)
            : null;
}
