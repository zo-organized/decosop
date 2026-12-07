using Core.Application.Messaging;
using Library.Application.Abstractions;
using Library.Domain;
using Sop.Application.Queries;
using Sop.Application.Queries.GetSopsForPages;
using Sop.Application.Queries.GetSopsForSources;
using Sop.Domain;

namespace DecoSOP.Services.Library;

/// <summary>
/// Answers the Library's SOP-state questions with the Sop module's batch queries (one read per
/// batch), translating the Sop module's states into the Library's terms.
/// </summary>
public sealed class SopStandingsReader(
    IQueryHandler<GetSopsForPagesQuery, IReadOnlyDictionary<int, SopInfo>> sopsForPages,
    IQueryHandler<GetSopsForSourcesQuery, IReadOnlyDictionary<int, SopInfo>> sopsForSources) : ISopStandings
{
    public async Task<IReadOnlyDictionary<int, PageSop>> ForPagesAsync(IReadOnlyCollection<int> pageIds, CancellationToken ct = default)
    {
        if (pageIds.Count == 0) return new Dictionary<int, PageSop>();
        var sops = await sopsForPages.HandleAsync(new GetSopsForPagesQuery(pageIds), ct);
        return sops.ToDictionary(s => s.Key, s => new PageSop(Standing(s.Value.State), s.Value.SourceCatalogId));
    }

    public async Task<IReadOnlyDictionary<int, SourceSop>> ForSourceFilesAsync(IReadOnlyCollection<int> fileIds, CancellationToken ct = default)
    {
        if (fileIds.Count == 0) return new Dictionary<int, SourceSop>();
        var sops = await sopsForSources.HandleAsync(new GetSopsForSourcesQuery(fileIds), ct);
        return sops.ToDictionary(s => s.Key, s => new SourceSop(Standing(s.Value.State), s.Value.PageId));
    }

    internal static SopStanding Standing(SopState state) => state switch
    {
        SopState.Imported => SopStanding.Imported,
        SopState.Flagged => SopStanding.Flagged,
        SopState.Official => SopStanding.Official,
        SopState.Retired => SopStanding.Retired,
        _ => SopStanding.None,
    };
}
