using Core.Application.Messaging;
using Library.Application.Queries.GetItemDestinations;
using Library.Application.Queries.GetRetiredItems;
using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>
/// Whether an address someone followed (an old link, bookmark or list entry) belongs to a retired
/// SOP, by the Library's one destination rule. Screens that would otherwise open the page or the
/// Word file show the retired notice instead. One read per question.
/// </summary>
public sealed class RetiredSopCheck(
    IQueryHandler<GetItemDestinationsQuery, IReadOnlyDictionary<ItemLocator, ItemTarget>> destinations,
    IQueryHandler<GetRetiredItemsQuery, IReadOnlyCollection<ItemLocator>> retiredItems)
{
    /// <summary>
    /// Every page and Word file that opens as a retired SOP (a fixed two reads), for screens that
    /// list catalog files or search hits directly and must leave them out.
    /// </summary>
    public Task<IReadOnlyCollection<ItemLocator>> AllAsync(CancellationToken ct = default)
        => retiredItems.HandleAsync(new GetRetiredItemsQuery(), ct);

    /// <summary>The catalog IDs of the retired SOPs' Word files that are still in the catalog.</summary>
    public async Task<HashSet<int>> RetiredSopFileIdsAsync(CancellationToken ct = default)
        => (await AllAsync(ct)).Where(i => i.Area == LibraryArea.Sops && i.Ref.Origin == ItemOrigin.SyncedFile)
            .Select(i => i.Ref.Id).ToHashSet();

    public Task<bool> IsRetiredFileAsync(LibraryArea area, int fileId, CancellationToken ct = default)
        => IsRetiredAsync(new ItemLocator(area, new ItemRef(ItemOrigin.SyncedFile, fileId)), ct);

    public Task<bool> IsRetiredPageAsync(LibraryArea area, int pageId, CancellationToken ct = default)
        => IsRetiredAsync(new ItemLocator(area, new ItemRef(ItemOrigin.BinderPage, pageId)), ct);

    private async Task<bool> IsRetiredAsync(ItemLocator item, CancellationToken ct)
    {
        if (item.Area != LibraryArea.Sops) return false;   // only SOPs are retired (D11)
        var found = await destinations.HandleAsync(new GetItemDestinationsQuery([item]), ct);
        return !LibraryItemRules.IsListed(found[item]);
    }
}
