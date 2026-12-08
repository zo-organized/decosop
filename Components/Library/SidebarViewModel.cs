using DecoSOP.Models;
using Library.Domain;
using Microsoft.AspNetCore.WebUtilities;

namespace DecoSOP.Components.Library;

/// <summary>
/// The left column's controls around the section tree: the SOPs / Docs switch, the search box and
/// the area's links. Everything here is navigation; the view only wires up typing and timers.
/// </summary>
public sealed class SidebarViewModel(LibrarySelection selection)
{
    public LibraryArea Area => selection.Area;

    /// <summary>Drives the area's accent colours (see app.css).</summary>
    public string ModeAttribute => Area == LibraryArea.Docs ? "doc" : "sop";

    public string HomeHref => LibraryLinks.Home(Area);
    /// <summary>New page starts in the selected section (spec §7.2); the editor lets the author change it.</summary>
    public string NewPageHref => LibraryLinks.NewPageHref(Area, selection.Section);
    public bool ShowsReviewImports => Area == LibraryArea.Sops;

    /// <summary>Switching area goes to its start page, which clears the selected section.</summary>
    public static string AreaHref(LibraryArea area) => LibraryLinks.Home(area);

    /// <summary>The text in the search box.</summary>
    public string Query { get; set; } = "";

    public string ResultsHref => $"/search?q={Uri.EscapeDataString(Query.Trim())}&from={(Area == LibraryArea.Docs ? "doc" : "sop")}";

    public bool HasQuery => !string.IsNullOrWhiteSpace(Query);

    public static bool IsResults(string uri) => LibraryLocation.PathOf(uri).StartsWith("/search", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Keeps the box in step with the page: a results page shows its own query (also when opened
    /// from a bookmark or reloaded); going anywhere else empties the box.
    /// </summary>
    public void FollowLocation(string uri)
    {
        Query = IsResults(uri) && Uri.TryCreate(uri, UriKind.Absolute, out var u)
                && QueryHelpers.ParseQuery(u.Query).TryGetValue("q", out var q) ? q.ToString() : "";
    }
}
