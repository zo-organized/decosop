using Library.Application.Queries.GetItemDestinations;

namespace Library.Application.Queries.GetRetiredItems;

/// <summary>
/// The pages and Word files that open as retired SOPs, for screens that must leave them out
/// before they know which items they will show (search filters them inside its index query).
/// Decided by the same rule as <see cref="GetItemDestinationsQuery"/>.
/// </summary>
public sealed record GetRetiredItemsQuery;
