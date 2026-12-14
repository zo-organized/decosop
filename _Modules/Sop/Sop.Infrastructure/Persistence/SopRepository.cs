using Microsoft.EntityFrameworkCore;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Infrastructure.Persistence;

/// <summary>SOP records inside a write scope. Every write is flushed at once (the scope's transaction holds it).</summary>
internal sealed class SopRepository(SopDbContext db) : ISopRepository
{
    public Task<SopRecord?> GetByIdAsync(int sopId, CancellationToken ct = default)
        => db.SopRecords.FirstOrDefaultAsync(s => s.SopId == sopId, ct);

    public Task<SopRecord?> GetByPageIdAsync(int pageId, CancellationToken ct = default)
        => db.SopRecords.FirstOrDefaultAsync(s => s.PageId == pageId, ct);

    public Task<SopRecord?> GetBySourcePathAsync(string sourceRelativePath, CancellationToken ct = default)
        => db.SopRecords.FirstOrDefaultAsync(s => s.SourceRelativePath == sourceRelativePath, ct);   // NOCASE column

    public async Task AddAsync(SopRecord sop, CancellationToken ct = default)
    {
        db.SopRecords.Add(sop);
        await db.SaveChangesAsync(ct);
    }

    public Task UpdateAsync(SopRecord sop, CancellationToken ct = default) => db.SaveChangesAsync(ct);

    public async Task<int> NextOfficialNumberAsync(int sopId, CancellationToken ct = default)
        => (await db.OfficialVersions.Where(v => v.SopId == sopId).MaxAsync(v => (int?)v.Number, ct) ?? 0) + 1;

    public async Task AddOfficialVersionAsync(OfficialVersion version, CancellationToken ct = default)
    {
        db.OfficialVersions.Add(version);
        await db.SaveChangesAsync(ct);
    }

    public Task<MigrationClosure?> GetMigrationClosureAsync(CancellationToken ct = default)
        => db.MigrationClosures.FirstOrDefaultAsync(ct);

    public async Task AddMigrationClosureAsync(MigrationClosure closure, CancellationToken ct = default)
    {
        db.MigrationClosures.Add(closure);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SopRecord>> GetUnpublishedImportsAsync(CancellationToken ct = default)
        => await db.SopRecords.Where(s => s.Origin == SopOrigin.WordImport
                && (s.State == SopState.Imported || s.State == SopState.Flagged || s.State == SopState.Reviewed))
            .OrderBy(s => s.SopId).ToListAsync(ct);

    public Task<MigrationMember?> GetMigrationMemberAsync(int sopId, CancellationToken ct = default)
        => db.MigrationMembers.FirstOrDefaultAsync(m => m.SopId == sopId, ct);

    public async Task AddMigrationMemberAsync(MigrationMember member, CancellationToken ct = default)
    {
        db.MigrationMembers.Add(member);
        await db.SaveChangesAsync(ct);
    }

    public Task<SourceResolution?> GetResolutionByOperationAsync(string operationId, CancellationToken ct = default)
        => db.SourceResolutions.FirstOrDefaultAsync(r => r.OperationId == operationId, ct);

    public async Task AddResolutionAsync(SourceResolution resolution, CancellationToken ct = default)
    {
        db.SourceResolutions.Add(resolution);
        await db.SaveChangesAsync(ct);
    }

    public Task<ArchiveBatch?> GetBatchByRequestKeyAsync(string requestKey, CancellationToken ct = default)
        => db.ArchiveBatches.Include(b => b.Entries).FirstOrDefaultAsync(b => b.RequestKey == requestKey, ct);

    public Task<ArchiveBatch?> GetBatchAsync(int batchId, CancellationToken ct = default)
        => db.ArchiveBatches.Include(b => b.Entries).FirstOrDefaultAsync(b => b.ArchiveBatchId == batchId, ct);

    public async Task<IReadOnlySet<int>> GetPendingArchiveSopIdsAsync(IReadOnlyCollection<int> sopIds, CancellationToken ct = default)
    {
        var ids = sopIds.ToList();
        return (await db.ArchiveEntries.Where(e => ids.Contains(e.SopId) && e.Status == ArchiveEntryStatus.Pending)
            .Select(e => e.SopId).ToListAsync(ct)).ToHashSet();
    }

    public Task<ArchiveEntry?> GetPendingArchiveEntryAsync(int sopId, CancellationToken ct = default)
        => db.ArchiveEntries.FirstOrDefaultAsync(e => e.SopId == sopId && e.Status == ArchiveEntryStatus.Pending, ct);

    public Task UpdateArchiveEntryAsync(ArchiveEntry entry, CancellationToken ct = default) => db.SaveChangesAsync(ct);

    public async Task AddBatchAsync(ArchiveBatch batch, CancellationToken ct = default)
    {
        db.ArchiveBatches.Add(batch);
        await db.SaveChangesAsync(ct);
    }

    public Task UpdateBatchAsync(ArchiveBatch batch, CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

/// <summary>Reads for queries, each on its own short-lived context.</summary>
internal sealed class SopReader(IDbContextFactory<SopDbContext> factory) : ISopReader
{
    public async Task<SopRecord?> GetByIdAsync(int sopId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SopRecords.AsNoTracking().FirstOrDefaultAsync(s => s.SopId == sopId, ct);
    }

    public async Task<SopRecord?> GetByPageIdAsync(int pageId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SopRecords.AsNoTracking().FirstOrDefaultAsync(s => s.PageId == pageId, ct);
    }

    public async Task<SopRecord?> GetBySourcePathAsync(string sourceRelativePath, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SopRecords.AsNoTracking().FirstOrDefaultAsync(s => s.SourceRelativePath == sourceRelativePath, ct);
    }

    public async Task<IReadOnlyList<SopRecord>> GetByPageIdsAsync(IReadOnlyCollection<int> pageIds, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var ids = pageIds.Distinct().ToList();
        return await db.SopRecords.AsNoTracking().Where(s => ids.Contains(s.PageId)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SopRecord>> GetBySourceCatalogIdsAsync(IReadOnlyCollection<int> catalogIds, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var ids = catalogIds.Distinct().Select(i => (int?)i).ToList();
        return await db.SopRecords.AsNoTracking().Where(s => ids.Contains(s.SourceCatalogId)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SopRecord>> GetByStatesAsync(IReadOnlyCollection<SopState> states, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var list = states.ToList();
        return await db.SopRecords.AsNoTracking().Where(s => list.Contains(s.State)).OrderBy(s => s.SopId).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<OfficialVersion>> GetOfficialVersionsAsync(int sopId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.OfficialVersions.AsNoTracking().Where(v => v.SopId == sopId)
            .OrderByDescending(v => v.Number).ToListAsync(ct);
    }

    public async Task<OfficialVersion?> GetOfficialVersionAsync(int officialVersionId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.OfficialVersions.AsNoTracking().FirstOrDefaultAsync(v => v.OfficialVersionId == officialVersionId, ct);
    }

    public async Task<IReadOnlyList<SopRecord>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SopRecords.AsNoTracking().OrderBy(s => s.SopId).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<OfficialVersionStamp>> GetOfficialVersionStampsAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.OfficialVersions.AsNoTracking().OrderBy(v => v.SopId).ThenBy(v => v.Number)
            .Select(v => new OfficialVersionStamp(v.OfficialVersionId, v.SopId, v.Number, v.CreatedAt, v.SavedBy, v.Reason))
            .ToListAsync(ct);
    }

    public async Task<MigrationClosure?> GetMigrationClosureAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.MigrationClosures.AsNoTracking().FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<MigrationMember>> GetMigrationMembersAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.MigrationMembers.AsNoTracking().OrderBy(m => m.SopId).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SourceResolution>> GetResolutionsAsync(int sopId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SourceResolutions.AsNoTracking().Where(r => r.SopId == sopId)
            .OrderByDescending(r => r.SourceResolutionId).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ArchiveBatch>> GetBatchesAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ArchiveBatches.AsNoTracking().Include(b => b.Entries)
            .OrderByDescending(b => b.ArchiveBatchId).ToListAsync(ct);
    }

    public async Task<ArchiveBatch?> GetBatchAsync(int batchId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ArchiveBatches.AsNoTracking().Include(b => b.Entries)
            .FirstOrDefaultAsync(b => b.ArchiveBatchId == batchId, ct);
    }
}
