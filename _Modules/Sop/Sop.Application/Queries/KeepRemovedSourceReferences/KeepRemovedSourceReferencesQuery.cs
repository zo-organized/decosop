namespace Sop.Application.Queries.KeepRemovedSourceReferences;

/// <summary>
/// The Sop module's answer to the File removal hook: of these catalog files that have left the
/// catalog, which are Official SOP sources whose Favorites must be kept (spec §6.2)? Throws if
/// the Binder cannot be read; the caller then keeps everything and asks again later.
/// </summary>
public sealed record KeepRemovedSourceReferencesQuery(IReadOnlyCollection<int> RemovedCatalogIds);
