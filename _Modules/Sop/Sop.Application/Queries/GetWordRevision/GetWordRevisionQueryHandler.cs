using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Application.Commands;

namespace Sop.Application.Queries.GetWordRevision;

public sealed class GetWordRevisionQueryHandler(ISopReader reader, ISourceFileCatalog catalog)
    : IQueryHandler<GetWordRevisionQuery, WordRevision?>
{
    public async Task<WordRevision?> HandleAsync(GetWordRevisionQuery query, CancellationToken ct = default)
    {
        var sop = await reader.GetByIdAsync(query.SopId, ct);
        if (sop is null) return null;
        var seen = await SourceChecks.ObserveAsync(catalog, sop, ct);
        return new WordRevision(sop.SopId, sop.PageId, sop.State, sop.Exception, sop.SourceRelativePath, sop.SourceCatalogId, seen, sop.ArchiveCheckHash);
    }
}
