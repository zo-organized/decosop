using System.Data.Common;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services.Online;
using Microsoft.EntityFrameworkCore;
using Sop.Application.Abstractions;
using Sop.Infrastructure.Persistence;

namespace DecoSOP.Services.Library;

/// <summary>
/// The Sop module's view of Binder pages, on the Sop write scope's connection and transaction.
/// Uses the same page logic as the Docs path (<see cref="OnlinePageWrites"/>); SOP pages live in
/// the "sop" area of the Binder.
/// </summary>
internal sealed class BinderSopPageStore : ISopPageStore, IAsyncDisposable
{
    private readonly OnlineDbContext _db;

    public BinderSopPageStore(DbConnection connection, DbTransaction transaction)
    {
        _db = new OnlineDbContext(new DbContextOptionsBuilder<OnlineDbContext>().UseSqlite(connection).Options);
        _db.Database.UseTransaction(transaction);
    }

    public async Task<SopPage?> GetPageAsync(int pageId, CancellationToken ct = default)
        => Map(await _db.Pages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pageId && p.DeletedAt == null, ct));

    public async Task<SopPage> CreatePageAsync(int? sectionId, string title, string html, string? savedBy,
        DateTime? createdAt = null, CancellationToken ct = default)
        => Map(await OnlinePageWrites.CreateAsync(_db, OnlineModule.Sop, sectionId, title, html, savedBy,
            createdAt ?? DateTime.UtcNow))!;

    public async Task<PageSaveOutcome> SavePageAsync(int pageId, int? sectionId, string title, string html,
        int expectedVersion, bool overwrite, string? savedBy, CancellationToken ct = default)
    {
        var (result, changed) = await OnlinePageWrites.SaveAsync(_db, pageId, sectionId, title, html, expectedVersion, overwrite, savedBy);
        var status = result.Status switch
        {
            OnlineSaveStatus.Conflict => PageSaveStatus.Conflict,
            OnlineSaveStatus.NotFound => PageSaveStatus.NotFound,
            _ => PageSaveStatus.Saved,
        };
        return new PageSaveOutcome(status, Map(result.Current), changed);
    }

    public async Task<SopPageVersion?> GetVersionAsync(int pageId, int versionId, CancellationToken ct = default)
        => await _db.PageVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId && v.PageId == pageId, ct) is { } v
            ? new SopPageVersion(v.Id, v.PageId, v.Version, v.Title, v.Html)
            : null;

    public Task<bool> DeletePageAsync(int pageId, CancellationToken ct = default)
        => OnlinePageWrites.DeleteAsync(_db, pageId, DateTime.UtcNow);

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    internal static SopPage? Map(OnlinePage? p) => p is null ? null
        : new SopPage(p.Id, p.Module, p.SectionId, p.Title, p.Html, p.Version, p.UpdatedAt, p.SavedBy);
}

public sealed class BinderSopPageStoreFactory : ISopPageStoreFactory
{
    public ISopPageStore Create(DbConnection connection, DbTransaction transaction) => new BinderSopPageStore(connection, transaction);
}

/// <summary>Section membership for section-wide acceptance.</summary>
public sealed class BinderSopPageDirectory(IDbContextFactory<OnlineDbContext> dbFactory) : ISopPageDirectory
{
    public async Task<IReadOnlyList<int>> GetPageIdsInSectionAsync(int sectionId, bool includeSubsections, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var sectionIds = new HashSet<int> { sectionId };
        if (includeSubsections)
        {
            var all = await db.Sections.AsNoTracking().Where(s => s.Module == OnlineModule.Sop)
                .Select(s => new { s.Id, s.ParentId }).ToListAsync(ct);
            bool added;
            do
            {
                added = false;
                foreach (var s in all)
                    if (s.ParentId is int pid && sectionIds.Contains(pid) && sectionIds.Add(s.Id)) added = true;
            } while (added);
        }
        return await db.Pages.AsNoTracking()
            .Where(p => p.DeletedAt == null && p.SectionId != null && sectionIds.Contains(p.SectionId.Value))
            .Select(p => p.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<int, SopPageFacts>> GetFactsAsync(IReadOnlyCollection<int> pageIds, CancellationToken ct = default)
    {
        if (pageIds.Count == 0) return new Dictionary<int, SopPageFacts>();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var ids = pageIds.Distinct().ToList();
        var pages = await db.Pages.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Title, p.SectionId, p.Version, Deleted = p.DeletedAt != null }).ToListAsync(ct);
        var sections = await db.Sections.AsNoTracking().Where(s => s.Module == OnlineModule.Sop)
            .Select(s => new { s.Id, s.ParentId, s.Name }).ToDictionaryAsync(s => s.Id, ct);

        string PathOf(int? sectionId)
        {
            var names = new List<string>();
            for (var id = sectionId; id is int i && sections.TryGetValue(i, out var s) && names.Count < 64; id = s.ParentId)
                names.Insert(0, s.Name);
            return string.Join(" / ", names);
        }

        return pages.ToDictionary(p => p.Id, p => new SopPageFacts(p.Id, p.Title, p.SectionId, PathOf(p.SectionId), p.Version, p.Deleted));
    }
}

/// <summary>After a committed SOP change: refresh open sidebars and the search index.</summary>
public sealed class SopNotifier(SyncNotificationService notify) : ISopNotifier
{
    public Task SopPagesChangedAsync() => notify.NotifyAsync(SyncScope.OnlineSop);
}
