using Core.Application.Messaging;
using DecoSOP.Models;
using DecoSOP.Services.Online;
using Sop.Application.Queries;
using Sop.Application.Queries.GetOfficialCopies;
using Sop.Application.Queries.GetSopsForPages;

namespace DecoSOP.Services.Library;

/// <summary>
/// The "official copy" rule (spec §6.2), as the screens use it: while an Official SOP's Word file
/// is still in the catalog, opening it (or its search hit) leads to the official page; working
/// copies of unaccepted imports are never opened by browsing, search or lists. Asks the Sop
/// module by ID only.
/// </summary>
public sealed class OfficialCopyLookup(
    IQueryHandler<GetOfficialCopiesQuery, IReadOnlyDictionary<int, OfficialCopy>> officialCopies,
    IQueryHandler<GetSopsForPagesQuery, IReadOnlyDictionary<int, SopInfo>> sopsForPages)
{
    public static string PageHref(int pageId) => $"/online/{OnlineModule.RouteSegment(OnlineModule.Sop)}/page/{pageId}";

    /// <summary>Official copies keyed by the Word file's catalog ID.</summary>
    public Task<IReadOnlyDictionary<int, OfficialCopy>> ForSourcesAsync(IReadOnlyCollection<int> catalogIds)
        => officialCopies.HandleAsync(new GetOfficialCopiesQuery(catalogIds));

    public async Task<OfficialCopy?> ForSourceAsync(int catalogId)
        => (await ForSourcesAsync([catalogId])).GetValueOrDefault(catalogId);

    /// <summary>SOP records keyed by page ID.</summary>
    public Task<IReadOnlyDictionary<int, SopInfo>> SopsForPagesAsync(IReadOnlyCollection<int> pageIds)
        => sopsForPages.HandleAsync(new GetSopsForPagesQuery(pageIds));

    public async Task<SopInfo?> SopForPageAsync(int pageId)
        => (await SopsForPagesAsync([pageId])).GetValueOrDefault(pageId);

    /// <summary>
    /// The tree as browsing shows it: pages that are unaccepted working copies (Imported or
    /// Flagged) are left out; they open only from Review imports. Changes the tree in place.
    /// </summary>
    public async Task<OnlineTree> WithoutWorkingCopiesAsync(OnlineTree tree)
    {
        var all = new List<OnlinePageInfo>(tree.RootPages);
        void Collect(IEnumerable<OnlineSectionNode> nodes)
        {
            foreach (var n in nodes) { all.AddRange(n.Pages); Collect(n.Children); }
        }
        Collect(tree.Sections);
        if (all.Count == 0) return tree;

        var sops = await SopsForPagesAsync(all.Select(p => p.Id).ToList());
        var hidden = sops.Values.Where(s => s.IsWorkingCopy).Select(s => s.PageId).ToHashSet();
        if (hidden.Count == 0) return tree;

        void Strip(IEnumerable<OnlineSectionNode> nodes)
        {
            foreach (var n in nodes) { n.Pages.RemoveAll(p => hidden.Contains(p.Id)); Strip(n.Children); }
        }
        Strip(tree.Sections);
        return new OnlineTree(tree.Sections, tree.RootPages.Where(p => !hidden.Contains(p.Id)).ToList());
    }
}
