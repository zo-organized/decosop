using Core.Application.Messaging;
using Library.Application.Abstractions;
using Library.Domain;

namespace Library.Application.Queries.GetSectionContents;

/// <summary>
/// A fixed number of reads whatever the section holds: its files, its pages, and the SOP state
/// of all of them in two batches. Never one read per row.
/// </summary>
public sealed class GetSectionContentsQueryHandler(ILibraryCatalog catalog, IBinderSections binder, ISopStandings sops)
    : IQueryHandler<GetSectionContentsQuery, SectionContents>
{
    public async Task<SectionContents> HandleAsync(GetSectionContentsQuery query, CancellationToken ct = default)
    {
        var key = query.Section;
        var (uploadFolderId, files) = await catalog.GetFilesAsync(key.Area, key.Path, ct);
        var pages = await binder.GetPagesAsync(key.Area, key.Path, ct);

        // Only the SOP area has SOP records (D11).
        var isSops = key.Area == LibraryArea.Sops;
        var pageSops = isSops ? await sops.ForPagesAsync(pages.Select(p => p.PageId).ToList(), ct) : Empty<PageSop>();
        var fileSops = isSops ? await sops.ForSourceFilesAsync(files.Select(f => f.FileId).ToList(), ct) : Empty<SourceSop>();

        var binderPages = pages.Select(p =>
        {
            var sop = pageSops.GetValueOrDefault(p.PageId);
            return new BinderPage(p.PageId, p.Title, p.Area, p.Section, sop?.Standing ?? SopStanding.None, sop?.SourceFileId,
                p.Body is { } body && PageBody.IsEmpty(body));
        });
        var syncedFiles = files.Select(f =>
        {
            var sop = fileSops.GetValueOrDefault(f.FileId);
            return new SyncedFile(f.FileId, f.Title, f.FileName, f.RelativePath, key.Area, f.Section,
                sop?.Standing ?? SopStanding.None, sop?.PageId);
        });

        return SectionContents.Compose(key, binderPages, syncedFiles, uploadFolderId);
    }

    private static IReadOnlyDictionary<int, T> Empty<T>() => new Dictionary<int, T>();
}
