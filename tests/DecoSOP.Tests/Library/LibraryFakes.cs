using Library.Application.Abstractions;
using Library.Domain;

namespace DecoSOP.Tests.Library;

/// <summary>In-memory stand-ins for the Library's ports, counting every read.</summary>
internal sealed class FakeLibraryWorld : ILibraryCatalog, IBinderSections, ISopStandings
{
    public List<(LibraryArea Area, SectionFolder Folder)> Folders { get; } = [];
    public List<(LibraryArea Area, CatalogFile File)> Files { get; } = [];
    public List<BinderPageRow> Pages { get; } = [];
    public List<(LibraryArea Area, SectionPath Path)> Sections { get; } = [];
    public Dictionary<int, PageSop> PageSops { get; } = [];
    public Dictionary<int, SourceSop> FileSops { get; } = [];
    public List<RetiredSop> Retired { get; } = [];
    public int Reads { get; private set; }

    public Task<IReadOnlyList<SectionFolder>> GetFoldersAsync(LibraryArea area, CancellationToken ct = default)
        => Read<SectionFolder>(Folders.Where(f => f.Area == area).Select(f => f.Folder));

    public Task<CatalogSection> GetFilesAsync(LibraryArea area, SectionPath within, CancellationToken ct = default)
    {
        Reads++;
        var own = Folders.Where(f => f.Area == area && !within.IsRoot && f.Folder.Path == within).Select(f => f.Folder.CatalogFolderId).FirstOrDefault();
        return Task.FromResult(new CatalogSection(own,
            Files.Where(f => f.Area == area && within.Contains(f.File.Section)).Select(f => f.File).ToList()));
    }

    public Task<CatalogFile?> GetFileAsync(LibraryArea area, int fileId, CancellationToken ct = default)
    {
        Reads++;
        return Task.FromResult(Files.Where(f => f.Area == area && f.File.FileId == fileId).Select(f => (CatalogFile?)f.File).FirstOrDefault());
    }

    public Task<IReadOnlyList<SectionPath>> GetSectionPathsAsync(LibraryArea area, CancellationToken ct = default)
        => Read<SectionPath>(Sections.Where(s => s.Area == area).Select(s => s.Path));

    public Task<IReadOnlyList<BinderPageRow>> GetPagesAsync(LibraryArea area, SectionPath within, CancellationToken ct = default)
        => Read<BinderPageRow>(Pages.Where(p => p.Area == area && within.Contains(p.Section)));

    public Task<IReadOnlyDictionary<int, PageSop>> ForPagesAsync(IReadOnlyCollection<int> pageIds, CancellationToken ct = default)
    {
        Reads++;
        return Task.FromResult<IReadOnlyDictionary<int, PageSop>>(PageSops.Where(p => pageIds.Contains(p.Key)).ToDictionary());
    }

    public Task<IReadOnlyDictionary<int, SourceSop>> ForSourceFilesAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct = default)
    {
        Reads++;
        return Task.FromResult<IReadOnlyDictionary<int, SourceSop>>(FileSops.Where(f => fileIds.Contains(f.Key)).ToDictionary());
    }

    public Task<IReadOnlyList<RetiredSop>> RetiredAsync(CancellationToken ct = default) => Read<RetiredSop>(Retired);

    private Task<IReadOnlyList<T>> Read<T>(IEnumerable<T> rows)
    {
        Reads++;
        return Task.FromResult<IReadOnlyList<T>>(rows.ToList());
    }
}
