namespace Library.Domain;

/// <summary>One section's own items, shown as a group in the middle column.</summary>
public sealed record SectionGroup(SectionPath Path, IReadOnlyList<LibraryItem> Items);

/// <summary>
/// Everything in a section and its subsections (spec §7.1): Binder pages and synced files
/// together, one group per section, the selected section first. Built only from items inside the
/// section, each shown at most once.
/// </summary>
public sealed class SectionContents
{
    private SectionContents(SectionKey key, IReadOnlyList<SectionGroup> groups, int? uploadFolderId)
    {
        Key = key;
        Groups = groups;
        UploadFolderId = uploadFolderId;
    }

    public SectionKey Key { get; }

    /// <summary>
    /// The synced folder that uploads to this section go into: the catalog folder at the section's
    /// own path. Null when the section exists only in the Binder (or is an area's top level), where
    /// today's upload has no folder to put a file in.
    /// </summary>
    public int? UploadFolderId { get; }

    /// <summary>Uploads are offered only where a synced folder can take the file.</summary>
    public bool CanUpload => UploadFolderId is not null;

    public IReadOnlyList<SectionGroup> Groups { get; }
    public IEnumerable<LibraryItem> Items => Groups.SelectMany(g => g.Items);

    public static SectionContents Compose(
        SectionKey key, IEnumerable<BinderPage> pages, IEnumerable<SyncedFile> files, int? uploadFolderId = null)
    {
        var rows = pages.Where(p => Inside(key, p.Area, p.Section)).Select(LibraryItemRules.Browse)
            .Concat(files.Where(f => Inside(key, f.Area, f.Section)).Select(LibraryItemRules.Browse))
            .OfType<LibraryItem>()
            .DistinctBy(i => i.Ref);

        var groups = rows
            .GroupBy(i => i.Section)
            .Select(g => new SectionGroup(g.Key, g
                .OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(i => i.Ref.Origin).ThenBy(i => i.Ref.Id).ToList()))
            .ToList();
        if (!groups.Any(g => g.Path == key.Path)) groups.Add(new SectionGroup(key.Path, []));

        return new SectionContents(key, groups.OrderBy(g => g.Path, SectionPath.TreeOrder).ToList(),
            key.Path.IsRoot ? null : uploadFolderId);
    }

    private static bool Inside(SectionKey key, LibraryArea area, SectionPath section)
        => area == key.Area && key.Path.Contains(section);
}
