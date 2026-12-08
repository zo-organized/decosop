using DecoSOP.Data;
using Library.Domain;
using Microsoft.EntityFrameworkCore;

namespace DecoSOP.Services.Library;

/// <summary>Turns parent-linked folder rows (catalog categories or Binder sections) into full section paths.</summary>
internal static class FolderPaths
{
    public sealed record Row(int Id, int? ParentId, string Name);

    /// <summary>Every folder row of the area's catalog: one read.</summary>
    public static Task<List<Row>> RowsAsync(AppDbContext db, LibraryArea area, CancellationToken ct)
        => area == LibraryArea.Docs
            ? db.DocumentCategories.AsNoTracking().Select(c => new Row(c.Id, c.ParentId, c.Name)).ToListAsync(ct)
            : db.SopCategories.AsNoTracking().Select(c => new Row(c.Id, c.ParentId, c.Name)).ToListAsync(ct);

    /// <summary>Each row's full path. A row whose parent chain is broken or loops is left out.</summary>
    public static Dictionary<int, SectionPath> Build(IReadOnlyCollection<Row> rows)
    {
        var byId = rows.ToDictionary(r => r.Id);
        var paths = new Dictionary<int, SectionPath>();

        SectionPath? PathOf(Row row, int depth)
        {
            if (paths.TryGetValue(row.Id, out var known)) return known;
            if (depth > rows.Count || string.IsNullOrWhiteSpace(row.Name)) return null;
            SectionPath? parent = row.ParentId is int pid
                ? byId.TryGetValue(pid, out var p) ? PathOf(p, depth + 1) : null
                : SectionPath.Root;
            if (parent is null) return null;
            return paths[row.Id] = parent.Child(row.Name);
        }

        foreach (var r in rows) PathOf(r, 0);
        return paths;
    }

    /// <summary>The IDs of the folders at or below <paramref name="within"/>.</summary>
    public static HashSet<int> Within(Dictionary<int, SectionPath> paths, SectionPath within)
        => paths.Where(p => within.Contains(p.Value)).Select(p => p.Key).ToHashSet();
}
