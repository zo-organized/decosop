namespace Sop.Application.Queries.GetOfficialCopies;

/// <summary>
/// "Is this catalog file ID an Official SOP's source, and if so, which page?" (spec §6.2). The
/// stored catalog ID is authoritative; paths are never consulted. Asked by browsing, search,
/// Favorites, To Review, custom lists and old links.
/// </summary>
public sealed record GetOfficialCopiesQuery(IReadOnlyCollection<int> SourceCatalogIds);

public sealed record OfficialCopy(int SopId, int PageId, int SourceCatalogId);
