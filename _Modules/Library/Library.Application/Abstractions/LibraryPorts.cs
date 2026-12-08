using Library.Domain;

namespace Library.Application.Abstractions;

/// <summary>A synced file as the catalog stores it, placed in its section.</summary>
public sealed record CatalogFile(int FileId, string Title, string FileName, string RelativePath, SectionPath Section);

/// <summary>A section's synced files, and the catalog ID of the folder at the section's own path (null if there is none).</summary>
public sealed record CatalogSection(int? FolderId, IReadOnlyList<CatalogFile> Files);

/// <summary>
/// The synced-file catalog of one area (the File capability), implemented by the host over
/// today's catalog. Each method is one read, however many rows it returns.
/// </summary>
public interface ILibraryCatalog
{
    /// <summary>Every synced folder of the area, with its catalog ID.</summary>
    Task<IReadOnlyList<SectionFolder>> GetFoldersAsync(LibraryArea area, CancellationToken ct = default);

    /// <summary>The files in a section and all its subsections, and the section's own folder.</summary>
    Task<CatalogSection> GetFilesAsync(LibraryArea area, SectionPath within, CancellationToken ct = default);

    /// <summary>One file by its catalog ID, placed in its section, or null when the catalog has no such file.</summary>
    Task<CatalogFile?> GetFileAsync(LibraryArea area, int fileId, CancellationToken ct = default);
}

/// <summary>
/// What the server can do to preview synced files, implemented by the host over the synced folders
/// and today's LibreOffice conversion. Nothing here launches an app or sends a download.
/// </summary>
public interface IFilePreviews
{
    /// <summary>Whether the file is on the server's disk.</summary>
    Task<bool> SourceExistsAsync(LibraryArea area, string relativePath, CancellationToken ct = default);

    /// <summary>Whether the converter that turns Office files into PDFs (LibreOffice) is installed.</summary>
    bool ConverterAvailable { get; }

    /// <summary>Makes (or reuses) the file's PDF preview; false when the converter couldn't read the file.</summary>
    Task<bool> ConvertAsync(LibraryArea area, CatalogFile file, CancellationToken ct = default);
}

/// <summary>
/// A Binder page (not deleted), placed in its section, with a sample of its body so the domain can
/// tell an empty page (<see cref="PageBody"/>). No sample means the body is unknown: not empty.
/// </summary>
public sealed record BinderPageRow(int PageId, string Title, LibraryArea Area, SectionPath Section, PageBodySample? Body = null);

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

    /// <summary>Every retired SOP record: its page ID and, if it was imported, its Word file's catalog ID.</summary>
    Task<IReadOnlyList<RetiredSop>> RetiredAsync(CancellationToken ct = default);
}

/// <summary>A retired SOP record. Its page is gone from the Binder; its Word file may still be on disk.</summary>
public sealed record RetiredSop(int PageId, int? SourceFileId);

/// <summary>A section's own synced folder and the names already used inside it (catalog and disk).</summary>
public sealed record SubfolderParent(int FolderId, IReadOnlyList<string> ChildNames);

/// <summary>
/// Creating synced folders, implemented by the host over today's folder-creation service (the
/// folder is made on disk first, then recorded in the catalog).
/// </summary>
public interface ILibraryFolders
{
    /// <summary>The section's own synced folder, or null when the section has none (Binder only, or the top level).</summary>
    Task<SubfolderParent?> ParentAsync(SectionKey section, CancellationToken ct = default);

    /// <summary>Creates the folder <paramref name="name"/> inside <paramref name="parentFolderId"/>.</summary>
    Task CreateAsync(LibraryArea area, int parentFolderId, string name, CancellationToken ct = default);
}
