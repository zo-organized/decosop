using DecoSOP.Data;
using Library.Application.Abstractions;
using Library.Domain;
using Microsoft.EntityFrameworkCore;

namespace DecoSOP.Services.Library;

/// <summary>
/// The Library's view of the synced-file catalog (<c>decosop.db</c>): SOP folders and files for
/// the SOP area, document folders and files for Docs. Two reads per call, whatever the row count.
/// </summary>
public sealed class CatalogLibrary(IDbContextFactory<AppDbContext> dbFactory) : ILibraryCatalog
{
    public async Task<IReadOnlyList<SectionFolder>> GetFoldersAsync(LibraryArea area, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var paths = FolderPaths.Build(await FolderRowsAsync(db, area, ct));
        return paths.Select(p => new SectionFolder(p.Value, p.Key)).ToList();
    }

    public async Task<CatalogSection> GetFilesAsync(LibraryArea area, SectionPath within, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var paths = FolderPaths.Build(await FolderRowsAsync(db, area, ct));
        int? ownFolder = within.IsRoot ? null : paths.Where(p => p.Value == within).Select(p => (int?)p.Key).Min();
        var ids = FolderPaths.Within(paths, within).ToList();
        if (ids.Count == 0) return new CatalogSection(ownFolder, []);

        var rows = area == LibraryArea.Docs
            ? await db.OfficeDocuments.AsNoTracking().Where(f => ids.Contains(f.CategoryId))
                .Select(f => new { f.Id, f.Title, f.FileName, f.StoredFileName, f.CategoryId }).ToListAsync(ct)
            : await db.SopFiles.AsNoTracking().Where(f => ids.Contains(f.CategoryId))
                .Select(f => new { f.Id, f.Title, f.FileName, f.StoredFileName, f.CategoryId }).ToListAsync(ct);
        return new CatalogSection(ownFolder,
            rows.Select(f => new CatalogFile(f.Id, f.Title, f.FileName, f.StoredFileName, paths[f.CategoryId])).ToList());
    }

    private static Task<List<FolderPaths.Row>> FolderRowsAsync(AppDbContext db, LibraryArea area, CancellationToken ct)
        => area == LibraryArea.Docs
            ? db.DocumentCategories.AsNoTracking().Select(c => new FolderPaths.Row(c.Id, c.ParentId, c.Name)).ToListAsync(ct)
            : db.SopCategories.AsNoTracking().Select(c => new FolderPaths.Row(c.Id, c.ParentId, c.Name)).ToListAsync(ct);
}
