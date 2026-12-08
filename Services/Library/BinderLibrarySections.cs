using DecoSOP.Data;
using DecoSOP.Models;
using Library.Application.Abstractions;
using Library.Domain;
using Microsoft.EntityFrameworkCore;

namespace DecoSOP.Services.Library;

/// <summary>
/// The Library's view of the Binder (<c>decosop-online.db</c>): sections and live pages of the
/// matching Binder module. Two reads per call, whatever the row count.
/// </summary>
public sealed class BinderLibrarySections(IDbContextFactory<OnlineDbContext> dbFactory) : IBinderSections
{
    public static string ModuleOf(LibraryArea area) => area == LibraryArea.Docs ? OnlineModule.Doc : OnlineModule.Sop;

    public async Task<IReadOnlyList<SectionPath>> GetSectionPathsAsync(LibraryArea area, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await SectionPathsAsync(db, area, ct)).Values.ToList();
    }

    public async Task<IReadOnlyList<BinderPageRow>> GetPagesAsync(LibraryArea area, SectionPath within, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var paths = await SectionPathsAsync(db, area, ct);
        var ids = FolderPaths.Within(paths, within).ToList();
        var includeTopLevel = within.IsRoot;
        var module = ModuleOf(area);

        var pages = await db.Pages.AsNoTracking()
            .Where(p => p.Module == module && p.DeletedAt == null
                        && ((p.SectionId != null && ids.Contains(p.SectionId.Value)) || (includeTopLevel && p.SectionId == null)))
            // Only a short body can be empty (PageBody.ScanLimit), so long bodies are never read here.
            .Select(p => new { p.Id, p.Title, p.SectionId, Length = p.Html.Length,
                               Short = p.Html.Length <= PageBody.ScanLimit ? p.Html : "" })
            .ToListAsync(ct);
        return pages.Select(p => new BinderPageRow(p.Id, p.Title, area,
                p.SectionId is int sid ? paths[sid] : SectionPath.Root, new PageBodySample(p.Short, p.Length)))
            .ToList();
    }

    private static async Task<Dictionary<int, SectionPath>> SectionPathsAsync(OnlineDbContext db, LibraryArea area, CancellationToken ct)
    {
        var module = ModuleOf(area);
        var rows = await db.Sections.AsNoTracking().Where(s => s.Module == module)
            .Select(s => new FolderPaths.Row(s.Id, s.ParentId, s.Name)).ToListAsync(ct);
        return FolderPaths.Build(rows);
    }
}
