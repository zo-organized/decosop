using Core.Application.Messaging;
using Library.Application.Queries.GetSectionContents;
using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>A button on a row: its label and link, and whether it opens a desktop app.</summary>
public sealed record ItemActionRow(string Label, string Href, bool OpensApp);

/// <summary>One row of the middle column. <see cref="Marker"/> is a second tag, "Empty" for a page with no content yet.</summary>
public sealed record SectionItemRow(
    ItemRef Ref, string Title, LibraryItemType Type, string TypeLabel, string Href, ItemActionRow? Primary, string? Marker = null);

/// <summary>A section's own items; subsections are groups that can be collapsed.</summary>
public sealed record SectionGroupRow(SectionPath Path, string Label, bool IsSelected, bool Collapsed, IReadOnlyList<SectionItemRow> Items);

/// <summary>
/// The middle column for a selected section: its Binder pages and synced files, grouped by
/// subsection, each with the link and button the Library's rules give it. Links carry the
/// selected section, so it stays selected while an item is open and after Back.
/// </summary>
public sealed class SectionContentsViewModel(
    IQueryHandler<GetSectionContentsQuery, SectionContents> sectionContents, LibrarySelection selection, LibraryLinks links)
{
    private readonly HashSet<SectionPath> _collapsed = [];

    public SectionContents? Contents { get; private set; }
    public SectionKey? Section => selection.Section;
    public bool IsLoading => Section is not null && Contents?.Key != Section;
    public string Title => Section is { } key ? key.Path.IsRoot ? AreaName(key.Area) : key.Path.Name : "";

    /// <summary>
    /// The section's one Upload action: shown only where uploads are supported today (the section
    /// has a synced folder), and it uploads into that folder. Null hides the button.
    /// </summary>
    public string? UploadHref
        => !IsLoading && Contents is { CanUpload: true } c ? LibraryLinks.UploadHref(c.Key, c.UploadFolderId!.Value) : null;

    /// <summary>Loads the selected section's contents when the selection changed (or when <paramref name="reload"/> is set).</summary>
    public async Task LoadAsync(bool reload = false)
    {
        if (Section is not { } key) { Contents = null; return; }
        if (!reload && Contents?.Key == key) return;
        if (Contents?.Key != key) _collapsed.Clear();
        Contents = await sectionContents.HandleAsync(new GetSectionContentsQuery(key));
    }

    public void ToggleGroup(SectionPath path)
    {
        if (!_collapsed.Remove(path)) _collapsed.Add(path);
    }

    public IReadOnlyList<SectionGroupRow> Groups
        => IsLoading || Contents is null
            ? []
            : Contents.Groups.Select(g => new SectionGroupRow(g.Path, GroupLabel(Contents.Key.Path, g.Path),
                    g.Path == Contents.Key.Path, _collapsed.Contains(g.Path),
                    g.Items.Select(Row).ToList()))
                .ToList();

    /// <summary>True when the row's page or file is the one open on the right.</summary>
    public static bool IsOpen(SectionItemRow row, string currentUri)
        => LibraryLocation.PathOf(row.Href).Equals(LibraryLocation.PathOf(currentUri), StringComparison.OrdinalIgnoreCase);

    private SectionItemRow Row(LibraryItem item)
        => new(item.Ref, item.Title, item.Type, TypeLabel(item.Type), links.Href(item.Destination, Section),
            item.PrimaryAction is { } a ? new ItemActionRow(ActionLabel(a.Kind), links.Href(a.Target, Section), LibraryLinks.OpensApp(a.Target)) : null,
            item.IsEmpty ? EmptyMarker : null);

    public const string EmptyMarker = "Empty";

    public static string ActionLabel(ItemActionKind kind) => kind switch
    {
        ItemActionKind.EditPage => "Edit page",
        ItemActionKind.OpenOriginal => "Open original",
        ItemActionKind.OpenInWord => "Open in Word",
        ItemActionKind.OpenInExcel => "Open in Excel",
        ItemActionKind.OpenInPowerPoint => "Open in PowerPoint",
        _ => "View file",
    };

    public static string TypeLabel(LibraryItemType type) => type switch
    {
        LibraryItemType.OfficialSop => "Official SOP",
        LibraryItemType.PrePilotSop => "Pre-pilot",
        LibraryItemType.SopAwaitingReview => "Waiting for review",
        LibraryItemType.DocPage => "Page",
        LibraryItemType.WordFile => "Word",
        LibraryItemType.Workbook => "Excel",
        LibraryItemType.Presentation => "PowerPoint",
        LibraryItemType.Pdf => "PDF",
        LibraryItemType.Image => "Image",
        _ => "File",
    };

    public static string AreaName(LibraryArea area) => area == LibraryArea.Docs ? "Docs" : "SOPs";

    /// <summary>A subsection is labelled by its path below the selected section ("Intake", "Forms / Intake").</summary>
    private static string GroupLabel(SectionPath selected, SectionPath group)
        => group == selected ? "" : SectionPath.Of(group.Segments.Skip(selected.Depth)).ToString();
}
