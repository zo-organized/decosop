using Core.Application.Messaging;
using Library.Application.Queries.GetSectionTree;
using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>
/// Where a synced folder opens: the Library section at its full path (spec §7.1). The SOPs and
/// Docs start-page cards link there, and an old folder bookmark (<c>/sops/category/{id}</c>,
/// <c>/documents/category/{id}</c>) is sent there, so a section opened from the tree, a card or
/// a bookmark shows the same contents and the same one Upload action. One read of the tree.
/// </summary>
public sealed class FolderSections(IQueryHandler<GetSectionTreeQuery, SectionTree> sectionTree)
{
    /// <summary>Every synced folder of the area, by catalog ID, with its section link.</summary>
    public async Task<IReadOnlyDictionary<int, string>> HrefsAsync(LibraryArea area, CancellationToken ct = default)
    {
        var tree = await sectionTree.HandleAsync(new GetSectionTreeQuery(area), ct);
        return tree.All
            .SelectMany(n => n.CatalogFolderIds.Select(id => (id, href: LibraryLinks.SectionHref(new SectionKey(area, n.Path)))))
            .ToDictionary(x => x.id, x => x.href);
    }

    /// <summary>The section link for one synced folder, or null if the folder no longer exists.</summary>
    public async Task<string?> HrefAsync(LibraryArea area, int folderId, CancellationToken ct = default)
        => (await HrefsAsync(area, ct)).GetValueOrDefault(folderId);

    /// <summary>
    /// Where an old folder bookmark goes: its area comes from the address (<c>/sops/category/…</c>
    /// or <c>/documents/category/…</c>), then the folder's section. Null if the folder is gone.
    /// </summary>
    public Task<string?> BookmarkHrefAsync(string bookmarkUri, int folderId, CancellationToken ct = default)
        => HrefAsync(LibraryLocation.AreaOf(bookmarkUri) ?? LibraryArea.Sops, folderId, ct);
}
