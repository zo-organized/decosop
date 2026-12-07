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
}
