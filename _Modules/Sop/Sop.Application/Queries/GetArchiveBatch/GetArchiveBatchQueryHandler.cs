using Core.Application.Messaging;
using Sop.Application.Abstractions;

namespace Sop.Application.Queries.GetArchiveBatch;

public sealed class GetArchiveBatchQueryHandler(ISopReader reader, ISopPageDirectory pages)
    : IQueryHandler<GetArchiveBatchQuery, ArchiveManifest?>
{
    public async Task<ArchiveManifest?> HandleAsync(GetArchiveBatchQuery query, CancellationToken ct = default)
    {
        var batch = await reader.GetBatchAsync(query.BatchId, ct);
        if (batch is null) return null;
        var sops = (await reader.GetAllAsync(ct)).Where(s => batch.Entries.Any(e => e.SopId == s.SopId)).ToDictionary(s => s.SopId, s => s.PageId);
        var facts = await pages.GetFactsAsync(sops.Values.ToList(), ct);
        string TitleOf(int sopId) => sops.TryGetValue(sopId, out var pageId) && facts.TryGetValue(pageId, out var f) ? f.Title : "";

        var rows = batch.Entries
            .OrderBy(e => e.SourceRelativePath, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.ArchiveEntryId)
            .Select(e => new ArchiveManifestRow(e.ArchiveEntryId, e.SopId, TitleOf(e.SopId), e.SourceRelativePath, e.ExpectedHash,
                e.Status, e.ArchivedPath, e.Verification, e.VerifiedAt, e.VerifiedBy, e.SupersededAt, e.SupersededReason))
            .ToList();
        return new ArchiveManifest(batch.ArchiveBatchId, batch.Department, batch.PreparedAt, batch.PreparedBy, rows);
    }
}
