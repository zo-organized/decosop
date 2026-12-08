using Core.Application.Messaging;
using DecoSOP.Data;
using DecoSOP.Services.Search;
using Library.Application.Queries.GetItemDestinations;
using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>
/// Where search hits open: by the Library's destination rule (spec §6.2), the same as browsing
/// and lists. One batch per results page.
/// </summary>
public sealed class SearchHitLinks(
    IQueryHandler<GetItemDestinationsQuery, IReadOnlyDictionary<ItemLocator, ItemTarget>> destinations, LibraryLinks links,
    RetiredSopCheck retired)
{
    /// <summary>
    /// The index entries search must leave out, as (module, id): retired SOPs' pages and Word
    /// files (spec §6.1), by the Library's rule.
    /// </summary>
    public async Task<IReadOnlyCollection<(string Module, int Id)>> HiddenAsync(CancellationToken ct = default)
        => (await retired.AllAsync(ct)).Select(Module).OfType<(string, int)>().ToList();

    private static (string Module, int Id)? Module(ItemLocator item) => (item.Area, item.Ref.Origin) switch
    {
        (LibraryArea.Sops, ItemOrigin.SyncedFile) => (SearchDb.ModuleSop, item.Ref.Id),
        (LibraryArea.Sops, ItemOrigin.BinderPage) => (SearchDb.ModuleOnlineSop, item.Ref.Id),
        (LibraryArea.Docs, ItemOrigin.SyncedFile) => (SearchDb.ModuleDoc, item.Ref.Id),
        (LibraryArea.Docs, ItemOrigin.BinderPage) => (SearchDb.ModuleOnlineDoc, item.Ref.Id),
        _ => null,
    };

    /// <summary>Links keyed by (module, id) as the search index stores them.</summary>
    public async Task<Dictionary<(string Module, int Id), string>> ForAsync(IEnumerable<SearchHit> hits)
    {
        var locators = hits.Select(h => (h.Module, h.FileId)).Distinct()
            .Select(h => (Hit: h, Locator: Locate(h.Module, h.FileId)))
            .Where(x => x.Locator is not null)
            .ToDictionary(x => x.Hit, x => x.Locator!);
        if (locators.Count == 0) return [];
        var found = await destinations.HandleAsync(new GetItemDestinationsQuery(locators.Values.ToList()));
        return locators.ToDictionary(x => x.Key, x => links.Href(found[x.Value]));
    }

    public static ItemLocator? Locate(string module, int id) => module switch
    {
        SearchDb.ModuleSop => new(LibraryArea.Sops, new ItemRef(ItemOrigin.SyncedFile, id)),
        SearchDb.ModuleDoc => new(LibraryArea.Docs, new ItemRef(ItemOrigin.SyncedFile, id)),
        SearchDb.ModuleOnlineSop => new(LibraryArea.Sops, new ItemRef(ItemOrigin.BinderPage, id)),
        SearchDb.ModuleOnlineDoc => new(LibraryArea.Docs, new ItemRef(ItemOrigin.BinderPage, id)),
        _ => null,
    };
}
