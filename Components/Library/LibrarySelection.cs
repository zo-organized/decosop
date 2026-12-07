using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>
/// Which area and section the Library shows, per browser tab. It follows the URL: a link that
/// names a section selects it; an area's start page clears it; anything else (opening a page or
/// file, even one linked from another section) leaves it alone. So the selection stays put when
/// staff open an item, and Back restores whatever the earlier URL named. Selecting a section is
/// ordinary navigation, not a command: nothing is stored.
/// </summary>
public sealed class LibrarySelection
{
    public LibraryArea Area { get; private set; } = LibraryArea.Sops;
    public SectionKey? Section { get; private set; }

    public event Action? Changed;

    public void Follow(string uri)
    {
        var (area, section) = (Area, Section);
        if (LibraryLocation.SectionOf(uri) is { } named)
        {
            Section = named;
            Area = named.Area;
        }
        else if (LibraryLocation.IsAreaHome(uri))
        {
            Section = null;
            Area = LibraryLocation.AreaOf(uri) ?? Area;
        }
        else if (Section is null && LibraryLocation.AreaOf(uri) is LibraryArea routeArea)
        {
            Area = routeArea;
        }

        if (area != Area || section != Section) Changed?.Invoke();
    }
}
