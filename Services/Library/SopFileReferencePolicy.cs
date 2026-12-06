using Core.Application.Messaging;
using DecoSOP.Models;
using Sop.Application.Queries.KeepRemovedSourceReferences;

namespace DecoSOP.Services.Library;

/// <summary>
/// Answers the folder sync's removal hook for SOP files: an Official SOP's Word original keeps
/// its Favorites when it leaves the catalog (archived), because they now lead to the page.
/// If the Binder cannot be read this throws, and the sync keeps the Favorites (fail safe).
/// </summary>
public sealed class SopFileReferencePolicy(IQueryHandler<KeepRemovedSourceReferencesQuery, IReadOnlySet<int>> keep)
    : IRemovedFileReferencePolicy
{
    public Task<IReadOnlySet<int>> KeepReferencesAsync(string fileEntityType, IReadOnlyCollection<int> removedFileIds, CancellationToken ct)
        => fileEntityType == ListEntity.SopFile
            ? keep.HandleAsync(new KeepRemovedSourceReferencesQuery(removedFileIds), ct)
            : Task.FromResult<IReadOnlySet<int>>(new HashSet<int>());
}
