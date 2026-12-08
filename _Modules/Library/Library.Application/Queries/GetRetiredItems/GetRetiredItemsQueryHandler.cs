using Core.Application.Messaging;
using Library.Application.Abstractions;
using Library.Application.Queries.GetItemDestinations;
using Library.Domain;

namespace Library.Application.Queries.GetRetiredItems;

/// <summary>Two reads: the retired SOP records, then the current SOP of their Word files.</summary>
public sealed class GetRetiredItemsQueryHandler(ISopStandings sops)
    : IQueryHandler<GetRetiredItemsQuery, IReadOnlyCollection<ItemLocator>>
{
    public async Task<IReadOnlyCollection<ItemLocator>> HandleAsync(GetRetiredItemsQuery query, CancellationToken ct = default)
    {
        var retired = await sops.RetiredAsync(ct);
        if (retired.Count == 0) return [];

        var pages = retired.Select(r => r.PageId).Distinct()
            .Select(id => new ItemLocator(LibraryArea.Sops, new ItemRef(ItemOrigin.BinderPage, id)));

        // A Word file imported again after its SOP was retired belongs to the new SOP: ask for the
        // file's current SOP and keep it only if the rule still says retired.
        var fileIds = retired.Where(r => r.SourceFileId is not null).Select(r => r.SourceFileId!.Value).Distinct().ToList();
        var current = fileIds.Count > 0 ? await sops.ForSourceFilesAsync(fileIds, ct) : new Dictionary<int, SourceSop>();
        var files = fileIds
            .Where(id => current.GetValueOrDefault(id) is { } s
                         && !LibraryItemRules.IsListed(LibraryItemRules.DestinationOfFile(LibraryArea.Sops, id, s.Standing, s.PageId)))
            .Select(id => new ItemLocator(LibraryArea.Sops, new ItemRef(ItemOrigin.SyncedFile, id)));

        return pages.Concat(files).ToList();
    }
}
