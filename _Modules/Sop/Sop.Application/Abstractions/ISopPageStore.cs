namespace Sop.Application.Abstractions;

/// <summary>A Binder page as the Sop module sees it (Pages capability data, by ID only).</summary>
public sealed record SopPage(
    int PageId, string Module, int? SectionId, string Title, string Html,
    int Version, DateTime UpdatedAt, string? SavedBy);

/// <summary>An earlier page version's content, for restore.</summary>
public sealed record SopPageVersion(int VersionId, int PageId, int Version, string Title, string Html);

public enum PageSaveStatus { Saved, Conflict, NotFound }

/// <summary>
/// Result of a page save. <see cref="ContentChanged"/> is false when only the location changed
/// (or nothing did); an official version is only recorded when content changed. On Conflict,
/// <see cref="Page"/> is what someone else saved.
/// </summary>
public sealed record PageSaveOutcome(PageSaveStatus Status, SopPage? Page, bool ContentChanged);

/// <summary>
/// Page reads and writes inside an <see cref="ISopWriteScope"/>: everything here commits or rolls
/// back together with the SOP records. Implemented by the host over the Binder (Pages capability).
/// Validation failures (empty title, page too large, missing folder) throw
/// <see cref="ArgumentException"/> / <see cref="InvalidOperationException"/> with a message for the user.
/// </summary>
public interface ISopPageStore
{
    Task<SopPage?> GetPageAsync(int pageId, CancellationToken ct = default);

    /// <summary>Creates a page in the SOP area. <paramref name="createdAt"/> defaults to now.</summary>
    Task<SopPage> CreatePageAsync(int? sectionId, string title, string html, string? savedBy,
        DateTime? createdAt = null, CancellationToken ct = default);

    /// <summary>
    /// Saves content and location. The previous content is kept as an ordinary page version.
    /// Refuses with Conflict when the page is no longer at <paramref name="expectedVersion"/>,
    /// unless <paramref name="overwrite"/> is set.
    /// </summary>
    Task<PageSaveOutcome> SavePageAsync(int pageId, int? sectionId, string title, string html,
        int expectedVersion, bool overwrite, string? savedBy, CancellationToken ct = default);

    Task<SopPageVersion?> GetVersionAsync(int pageId, int versionId, CancellationToken ct = default);

    /// <summary>Hides the page (soft delete). False if it was already gone.</summary>
    Task<bool> DeletePageAsync(int pageId, CancellationToken ct = default);
}

/// <summary>A page's facts without its content: what the migration screens show and compare.</summary>
public sealed record SopPageFacts(int PageId, string Title, int? SectionId, string SectionPath, int Version, bool Deleted);

/// <summary>Read-only page lookups that need no transaction.</summary>
public interface ISopPageDirectory
{
    /// <summary>Live pages in a section, optionally including its subsections.</summary>
    Task<IReadOnlyList<int>> GetPageIdsInSectionAsync(int sectionId, bool includeSubsections, CancellationToken ct = default);

    /// <summary>Title, section path ("Surgery / Forms") and current version of each page, deleted ones included.</summary>
    Task<IReadOnlyDictionary<int, SopPageFacts>> GetFactsAsync(IReadOnlyCollection<int> pageIds, CancellationToken ct = default);
}
