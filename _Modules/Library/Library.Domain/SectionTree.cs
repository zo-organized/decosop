namespace Library.Domain;

/// <summary>A folder that exists in the catalog (with its catalog ID) or only in the Binder (no ID).</summary>
public sealed record SectionFolder(SectionPath Path, int? CatalogFolderId = null);

/// <summary>A section in the left-hand tree.</summary>
public sealed class SectionNode
{
    internal SectionNode(SectionPath path, int? catalogFolderId)
    {
        Path = path;
        CatalogFolderId = catalogFolderId;
    }

    public SectionPath Path { get; }
    public string Name => Path.Name;

    /// <summary>The synced folder's catalog ID, when the section exists on disk (for pins, colours and Favorites).</summary>
    public int? CatalogFolderId { get; internal set; }

    /// <summary>
    /// Every catalog folder merged into this section (usually one; two rows whose names differ only
    /// in case share a section), so an old link to any of them opens it.
    /// </summary>
    public IReadOnlyList<int> CatalogFolderIds => _catalogFolderIds;
    internal readonly List<int> _catalogFolderIds = [];

    public IReadOnlyList<SectionNode> Children => _children;
    internal readonly List<SectionNode> _children = [];
}

/// <summary>
/// The left-hand tree of an area: the synced folders and the Binder sections merged by full
/// path (spec §7.1), so a department's pages and files sit under one section.
/// </summary>
public sealed class SectionTree
{
    private SectionTree(LibraryArea area, IReadOnlyList<SectionNode> roots)
    {
        Area = area;
        Roots = roots;
    }

    public LibraryArea Area { get; }
    public IReadOnlyList<SectionNode> Roots { get; }

    public IEnumerable<SectionNode> All => Walk(Roots);

    public SectionNode? Find(SectionPath path) => All.FirstOrDefault(n => n.Path == path);

    /// <summary>
    /// Merges folders from any source. The first spelling of a name wins, so pass the catalog's
    /// folders first; a missing parent is added, so every section is reachable.
    /// </summary>
    public static SectionTree Merge(LibraryArea area, IEnumerable<SectionFolder> folders)
    {
        var nodes = new Dictionary<SectionPath, SectionNode>();
        var roots = new List<SectionNode>();

        SectionNode Ensure(SectionPath path)
        {
            if (nodes.TryGetValue(path, out var node)) return node;
            node = new SectionNode(path, null);
            nodes[path] = node;
            if (path.Parent is { IsRoot: false } parent) Ensure(parent)._children.Add(node);
            else roots.Add(node);
            return node;
        }

        foreach (var folder in folders.Where(f => !f.Path.IsRoot))
        {
            var node = Ensure(folder.Path);
            node.CatalogFolderId ??= folder.CatalogFolderId;
            if (folder.CatalogFolderId is int id) node._catalogFolderIds.Add(id);
        }

        Sort(roots);
        return new SectionTree(area, roots);
    }

    private static void Sort(List<SectionNode> list)
    {
        list.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        foreach (var n in list) Sort(n._children);
    }

    private static IEnumerable<SectionNode> Walk(IEnumerable<SectionNode> nodes)
    {
        foreach (var n in nodes)
        {
            yield return n;
            foreach (var c in Walk(n.Children)) yield return c;
        }
    }
}
