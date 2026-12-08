namespace Sop.Application.Queries.GetSopsForSources;

/// <summary>
/// The SOP records imported from these Word files, keyed by the file's catalog ID, in any state.
/// Files without one are simply absent. Where a file has had more than one SOP (one retired, one
/// imported again), the one that is not retired, else the newest, is returned.
/// </summary>
public sealed record GetSopsForSourcesQuery(IReadOnlyCollection<int> SourceCatalogIds);
