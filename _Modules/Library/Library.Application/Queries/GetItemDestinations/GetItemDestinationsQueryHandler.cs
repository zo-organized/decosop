using Core.Application.Messaging;
using Library.Application.Abstractions;
using Library.Domain;

namespace Library.Application.Queries.GetItemDestinations;

public sealed class GetItemDestinationsQueryHandler(ISopStandings sops)
    : IQueryHandler<GetItemDestinationsQuery, IReadOnlyDictionary<ItemLocator, ItemTarget>>
{
    public async Task<IReadOnlyDictionary<ItemLocator, ItemTarget>> HandleAsync(GetItemDestinationsQuery query, CancellationToken ct = default)
    {
        var items = query.Items.Distinct().ToList();
        List<int> SopIds(ItemOrigin origin)
            => items.Where(i => i.Area == LibraryArea.Sops && i.Ref.Origin == origin).Select(i => i.Ref.Id).ToList();

        var pageIds = SopIds(ItemOrigin.BinderPage);
        var fileIds = SopIds(ItemOrigin.SyncedFile);
        var pageSops = pageIds.Count > 0 ? await sops.ForPagesAsync(pageIds, ct) : new Dictionary<int, PageSop>();
        var fileSops = fileIds.Count > 0 ? await sops.ForSourceFilesAsync(fileIds, ct) : new Dictionary<int, SourceSop>();

        return items.ToDictionary(i => i, i => i.Ref.Origin == ItemOrigin.BinderPage
            ? LibraryItemRules.DestinationOfPage(i.Area, i.Ref.Id,
                pageSops.GetValueOrDefault(i.Ref.Id)?.Standing ?? SopStanding.None, pageSops.GetValueOrDefault(i.Ref.Id)?.SourceFileId)
            : LibraryItemRules.DestinationOfFile(i.Area, i.Ref.Id,
                fileSops.GetValueOrDefault(i.Ref.Id)?.Standing ?? SopStanding.None, fileSops.GetValueOrDefault(i.Ref.Id)?.PageId));
    }
}
