using Library.Domain;

namespace Library.Application.Queries.GetItemDestinations;

/// <summary>
/// Where these pages and files open, by the same rule browsing uses (spec §6.2), for screens that
/// list items found some other way: search results and Favorites / To Review / custom lists.
/// </summary>
public sealed record GetItemDestinationsQuery(IReadOnlyCollection<ItemLocator> Items);

/// <summary>A page or file and the area it belongs to (file IDs are numbered per area).</summary>
public sealed record ItemLocator(LibraryArea Area, ItemRef Ref);
