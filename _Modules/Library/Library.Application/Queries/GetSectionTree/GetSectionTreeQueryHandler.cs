using Core.Application.Messaging;
using Library.Application.Abstractions;
using Library.Domain;

namespace Library.Application.Queries.GetSectionTree;

public sealed class GetSectionTreeQueryHandler(ILibraryCatalog catalog, IBinderSections binder)
    : IQueryHandler<GetSectionTreeQuery, SectionTree>
{
    public async Task<SectionTree> HandleAsync(GetSectionTreeQuery query, CancellationToken ct = default)
    {
        var folders = await catalog.GetFoldersAsync(query.Area, ct);
        var sections = await binder.GetSectionPathsAsync(query.Area, ct);
        // Catalog folders first: their spelling and catalog IDs win.
        return SectionTree.Merge(query.Area, folders.Concat(sections.Select(p => new SectionFolder(p))));
    }
}
