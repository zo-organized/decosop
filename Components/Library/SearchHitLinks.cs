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
    IQueryHandler<GetItemDestinationsQuery, IReadOnlyDictionary<ItemLocator, ItemTarget>> destinations, LibraryLinks links)
{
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
