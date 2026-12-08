using DecoSOP.Services;
using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>Where the Office links point: each area's client-facing base and its folder on this server.</summary>
public sealed record OfficeLinkSettings(string? SopOpenBase, string SopRoot, string? DocOpenBase, string DocRoot);

/// <summary>
/// Turns Library targets into links, in one place, so browsing, search and lists produce the same
/// link for the same item. Office links reuse the existing <see cref="OfficeProtocol"/>.
/// </summary>
public sealed class LibraryLinks(OfficeLinkSettings office)
{
    public static string AreaSegment(LibraryArea area) => area == LibraryArea.Docs ? "documents" : "sops";

    /// <summary>The area's start page.</summary>
    public static string Home(LibraryArea area) => area == LibraryArea.Docs ? "/documents" : "/";

    /// <summary>The page that selects a section (the middle column shows its contents).</summary>
    public static string SectionHref(SectionKey key) => LibraryLocation.WithSection($"/{AreaSegment(key.Area)}/section", key);

    /// <summary>
    /// The upload page for a section's synced folder. It carries the section so the middle column
    /// keeps it; the upload page pre-selects the folder.
    /// </summary>
    public static string UploadHref(SectionKey section, int folderId)
        => LibraryLocation.WithSection($"/{AreaSegment(section.Area)}/upload?categoryId={folderId}", section);

    /// <summary>
    /// The new-page editor. With a section selected it carries that section, and the editor's
    /// "Save in" starts there (the author can change it).
    /// </summary>
    public static string NewPageHref(LibraryArea area, SectionKey? section)
    {
        var href = $"/online/{AreaSegment(area)}/new";
        return section is { } key && key.Area == area && !key.Path.IsRoot ? LibraryLocation.WithSection(href, key) : href;
    }

    /// <summary>Office links open a desktop app; everything else is a page of this app.</summary>
    public static bool OpensApp(ItemTarget target) => target is OfficeAppTarget;

    public string Href(ItemTarget target) => target switch
    {
        PageTarget p => $"/online/{AreaSegment(p.Area)}/page/{p.PageId}",
        PageEditorTarget e => $"/online/{AreaSegment(e.Area)}/page/{e.PageId}/edit",
        FileTarget f => $"/{AreaSegment(f.Area)}/{f.FileId}",
        OfficeAppTarget o => OfficeHref(o),
        ReviewImportsTarget => "/review-imports",
        // The item's own address, which shows the retired notice (never the Word content).
        RetiredSopTarget { Item.Origin: ItemOrigin.BinderPage } r => $"/online/{AreaSegment(r.Area)}/page/{r.Item.Id}",
        RetiredSopTarget r => $"/{AreaSegment(r.Area)}/{r.Item.Id}",
        _ => throw new ArgumentOutOfRangeException(nameof(target), target, null),
    };

    /// <summary>The link, carrying the selected section so it stays selected there and after Back.</summary>
    public string Href(ItemTarget target, SectionKey? keep)
        => keep is null || OpensApp(target) ? Href(target) : LibraryLocation.WithSection(Href(target), keep);

    private string OfficeHref(OfficeAppTarget o)
    {
        var (openBase, root) = o.Area == LibraryArea.Docs ? (office.DocOpenBase, office.DocRoot) : (office.SopOpenBase, office.SopRoot);
        var localPath = Path.Combine(root, o.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        return OfficeProtocol.OpenForEditUri(o.FileName, o.RelativePath, openBase, localPath)
               ?? Href(new FileTarget(o.Area, o.FileId));
    }
}
