using Library.Domain;

namespace Library.Application.Abstractions;

/// <summary>A synced file as the catalog stores it, placed in its section.</summary>
public sealed record CatalogFile(int FileId, string Title, string FileName, string RelativePath, SectionPath Section);

/// <summary>
/// The synced-file catalog of one area (the File capability), implemented by the host over
/// today's catalog. Each method is one read, however many rows it returns.
/// </summary>
public interface ILibraryCatalog
{
    /// <summary>Every synced folder of the area, with its catalog ID.</summary>
    Task<IReadOnlyList<SectionFolder>> GetFoldersAsync(LibraryArea area, CancellationToken ct = default);

    /// <summary>The files in a section and all its subsections.</summary>
    Task<IReadOnlyList<CatalogFile>> GetFilesAsync(LibraryArea area, SectionPath within, CancellationToken ct = default);
}

/// <summary>A Binder page (not deleted), placed in its section.</summary>
public sealed record BinderPageRow(int PageId, string Title, LibraryArea Area, SectionPath Section);

/// <summary>The Binder's sections and pages (the Pages capability), implemented by the host.</summary>
public interface IBinderSections
{
    /// <summary>Every Binder section of the area.</summary>
    Task<IReadOnlyList<SectionPath>> GetSectionPathsAsync(LibraryArea area, CancellationToken ct = default);

    /// <summary>The pages in a section and all its subsections.</summary>
    Task<IReadOnlyList<BinderPageRow>> GetPagesAsync(LibraryArea area, SectionPath within, CancellationToken ct = default);
}

/// <summary>The SOP record behind a Binder page.</summary>
public sealed record PageSop(SopStanding Standing, int? SourceFileId);

/// <summary>The SOP imported from a synced Word file.</summary>
public sealed record SourceSop(SopStanding Standing, int PageId);

/// <summary>
/// The stored state of SOP records, asked in batches by page ID or by the Word file's catalog ID
/// (the Sop module's queries). Pages and files without an SOP record are simply absent.
/// </summary>
public interface ISopStandings
{
    Task<IReadOnlyDictionary<int, PageSop>> ForPagesAsync(IReadOnlyCollection<int> pageIds, CancellationToken ct = default);
    Task<IReadOnlyDictionary<int, SourceSop>> ForSourceFilesAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct = default);
}
