using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Application.Commands.PrepareArchiveBatch;
using Sop.Domain;

namespace Sop.Application.Queries.GetArchiveOverview;

public sealed class GetArchiveOverviewQueryHandler(ISopReader reader) : IQueryHandler<GetArchiveOverviewQuery, ArchiveOverview>
{
    public async Task<ArchiveOverview> HandleAsync(GetArchiveOverviewQuery query, CancellationToken ct = default)
    {
        var closed = await reader.GetMigrationClosureAsync(ct) is not null;
        var published = (await reader.GetMigrationMembersAsync(ct)).Where(m => m.WasPublished).Select(m => m.SopId).ToHashSet();
        var batches = await reader.GetBatchesAsync(ct);
        // Waiting = not in an active (pending) entry; superseded entries are history.
        var batched = batches.SelectMany(b => b.Entries).Where(e => e.Status == ArchiveEntryStatus.Pending).Select(e => e.SopId).ToHashSet();
        var sops = (await reader.GetAllAsync(ct)).Where(s => published.Contains(s.SopId) && s.SourceRelativePath is not null).ToList();

        var departments = sops
            .GroupBy(s => Department(s.SourceRelativePath!), StringComparer.OrdinalIgnoreCase)
            .Select(g => new ArchiveDepartment(g.Key,
                g.Count(s => !batched.Contains(s.SopId) && PrepareArchiveBatchCommandHandler.Eligibility(s) is null),
                g.Count(s => s.IsArchived)))
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var summaries = batches.Select(b => new ArchiveBatchSummary(b.ArchiveBatchId, b.Department, b.PreparedAt, b.PreparedBy,
            b.Entries.Count(e => e.Status != ArchiveEntryStatus.Superseded), b.Entries.Count(e => e.Status == ArchiveEntryStatus.Verified),
            b.Entries.Count(e => e.Status == ArchiveEntryStatus.Superseded))).ToList();

        var inventory = batches.SelectMany(b => b.Entries)
            .Where(e => e.Status == ArchiveEntryStatus.Verified)
            .Select(e => new ArchiveInventoryRow(e.SopId, e.ArchiveBatchId, e.SourceRelativePath, e.ArchivedPath!, e.Verification!.Value, e.VerifiedAt!.Value, e.VerifiedBy))
            .OrderBy(r => r.SourceRelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ArchiveOverview(closed, departments, summaries, inventory);
    }

    /// <summary>The first folder under the SOP root; files at the root form the "(top level)" department.</summary>
    public static string Department(string sourceRelativePath)
    {
        var slash = sourceRelativePath.IndexOf('/');
        return slash > 0 ? sourceRelativePath[..slash] : "";
    }
}
