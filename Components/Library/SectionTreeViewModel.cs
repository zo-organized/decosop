using Core.Application.Messaging;
using Library.Application.Queries.GetSectionTree;
using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>One visible line of the section tree.</summary>
public sealed record SectionTreeRow(
    SectionNode Node, int Depth, bool HasChildren, bool Expanded, bool Selected, string Href, FolderLook Look);

/// <summary>
/// The left column: the selected area's sections, with their expanded state. Choosing a section is
/// a link (<see cref="SectionTreeRow.Href"/>), so the browser's history records it like any page.
/// </summary>
public sealed class SectionTreeViewModel(
    IQueryHandler<GetSectionTreeQuery, SectionTree> sectionTree, LibrarySelection selection, IFolderLooks folderLooks)
{
    private readonly HashSet<SectionPath> _expanded = [];
    private IReadOnlyDictionary<int, FolderLook> _looks = new Dictionary<int, FolderLook>();
    private SectionKey? _revealed;

    public SectionTree? Tree { get; private set; }
    public LibraryArea Area => selection.Area;
    public bool IsLoading => Tree is null || Tree.Area != selection.Area;

    /// <summary>Loads the area's tree when the area changed (or when <paramref name="reload"/> is set), and opens the way to the selected section.</summary>
    public async Task LoadAsync(bool reload = false)
    {
        if (reload || IsLoading)
        {
            var area = selection.Area;
            var tree = await sectionTree.HandleAsync(new GetSectionTreeQuery(area));
            _looks = await folderLooks.ForAreaAsync(area);
            if (Tree?.Area != area) _expanded.Clear();
            Tree = tree;
        }
        RevealSelection();
    }

    public void Toggle(SectionPath path)
    {
        if (!_expanded.Remove(path)) _expanded.Add(path);
    }

    public IReadOnlyList<SectionTreeRow> Rows
    {
        get
        {
            var rows = new List<SectionTreeRow>();
            if (IsLoading) return rows;
            void Add(IEnumerable<SectionNode> nodes, int depth)
            {
                foreach (var node in nodes.OrderByDescending(n => Look(n).Pinned))
                {
                    var expanded = _expanded.Contains(node.Path);
                    rows.Add(new SectionTreeRow(node, depth, node.Children.Count > 0, expanded,
                        selection.Section == new SectionKey(Tree!.Area, node.Path),
                        LibraryLinks.SectionHref(new SectionKey(Tree.Area, node.Path)), Look(node)));
                    if (expanded) Add(node.Children, depth + 1);
                }
            }
            Add(Tree!.Roots, 0);
            return rows;
        }
    }

    private FolderLook Look(SectionNode node)
        => node.CatalogFolderId is int id && _looks.TryGetValue(id, out var look) ? look : FolderLook.Plain;

    /// <summary>A newly selected section's parents are opened once; the user can close them again.</summary>
    private void RevealSelection()
    {
        if (selection.Section is not { } key || key == _revealed || key.Area != Tree?.Area) return;
        _revealed = key;
        for (var p = key.Path.Parent; p is { IsRoot: false }; p = p.Parent) _expanded.Add(p);
    }
}
