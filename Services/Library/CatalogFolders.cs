using DecoSOP.Data;
using Library.Application.Abstractions;
using Library.Domain;
using Microsoft.EntityFrameworkCore;

namespace DecoSOP.Services.Library;

/// <summary>
/// Creates synced folders through today's folder-creation service (<see cref="FolderFileService{TCat,TFile}.CreateCategoryAsync"/>):
/// the real folder first, then the catalog row, under the page's shared lock as the start page's
/// "+ New Folder" does. Afterwards every open tree and section list refreshes.
/// </summary>
public sealed class CatalogFolders(
    IDbContextFactory<AppDbContext> dbFactory, SopFileService sops, DocumentService docs,
    DataCacheService cache, SyncNotificationService sync) : ILibraryFolders
{
    public async Task<SubfolderParent?> ParentAsync(SectionKey section, CancellationToken ct = default)
    {
        if (section.Path.IsRoot) return null;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await FolderPaths.RowsAsync(db, section.Area, ct);
        var paths = FolderPaths.Build(rows);
        var own = paths.Where(p => p.Value == section.Path).Select(p => p.Key).ToHashSet();
        if (own.Count == 0) return null;
        var folderId = own.Min();

        // Names already used: the catalog's subfolders, and anything on disk the sync hasn't recorded yet.
        var names = rows.Where(r => r.ParentId is int pid && own.Contains(pid)).Select(r => r.Name).ToList();
        var disk = Path.Combine([RootOf(section.Area), .. paths[folderId].Segments]);
        if (Directory.Exists(disk))
            names.AddRange(Directory.EnumerateFileSystemEntries(disk).Select(Path.GetFileName).OfType<string>());
        return new SubfolderParent(folderId, names);
    }

    public async Task CreateAsync(LibraryArea area, int parentFolderId, string name, CancellationToken ct = default)
    {
        await cache.RunExclusiveAsync(async () =>
        {
            if (area == LibraryArea.Docs) await docs.CreateCategoryAsync(name, parentFolderId);
            else await sops.CreateCategoryAsync(name, parentFolderId);
        });
        if (area == LibraryArea.Docs) cache.InvalidateDoc(); else cache.InvalidateSop();
        await sync.NotifyAsync(area == LibraryArea.Docs ? SyncScope.Doc : SyncScope.Sop);
    }

    private static string RootOf(LibraryArea area)
        => area == LibraryArea.Docs ? DocumentService.GetUploadDirectory() : SopFileService.GetUploadDirectory();
}
