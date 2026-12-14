using Library.Domain;
using Microsoft.AspNetCore.WebUtilities;

namespace DecoSOP.Components.Library;

/// <summary>
/// Reads and writes the Library's place in a URL. The selected section travels as one query
/// parameter (<c>in</c>), so it survives opening an item, reloading and the browser's Back button.
/// Each folder name is escaped on its own, so a name containing "/" cannot be misread.
/// </summary>
public static class LibraryLocation
{
    public const string SectionParameter = "in";

    public static string WithSection(string href, SectionKey key)
    {
        var value = string.Join('/', new[] { LibraryLinks.AreaSegment(key.Area) }
            .Concat(key.Path.Segments.Select(Uri.EscapeDataString)));
        var separator = href.Contains('?') ? '&' : '?';
        return $"{href}{separator}{SectionParameter}={Uri.EscapeDataString(value)}";
    }

    /// <summary>The section named in the URL, or null if none (or it is malformed).</summary>
    public static SectionKey? SectionOf(string uri)
    {
        var value = Query(uri).TryGetValue(SectionParameter, out var v) ? v.ToString() : null;
        if (string.IsNullOrEmpty(value)) return null;
        var parts = value.Split('/');
        LibraryArea? area = parts[0] switch { "sops" => LibraryArea.Sops, "documents" => LibraryArea.Docs, _ => null };
        if (area is null) return null;
        try { return new SectionKey(area.Value, SectionPath.Of(parts.Skip(1).Select(Uri.UnescapeDataString))); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>Review imports has a list column of its own, which takes the place of the section's contents.</summary>
    public static bool HasOwnList(string uri) => Starts(PathOf(uri), "/review-imports");

    /// <summary>Which area a URL belongs to, or null for pages that belong to neither (Settings, Favorites).</summary>
    public static LibraryArea? AreaOf(string uri)
    {
        var path = PathOf(uri);
        if (Starts(path, "/documents") || Starts(path, "/online/documents")) return LibraryArea.Docs;
        if (path == "/" || Starts(path, "/sops") || Starts(path, "/online/sops") || Starts(path, "/review-imports")) return LibraryArea.Sops;
        if (Starts(path, "/search"))
            return Query(uri).TryGetValue("from", out var from) && from.ToString() is "doc" or "odoc" ? LibraryArea.Docs : LibraryArea.Sops;
        return null;
    }

    /// <summary>An area's start page: arriving there clears the selected section.</summary>
    public static bool IsAreaHome(string uri)
        => PathOf(uri).TrimEnd('/') is "" or "/sops" or "/documents" or "/online/sops" or "/online/documents";

    public static string PathOf(string uri)
    {
        try { return new Uri(uri).AbsolutePath; }
        catch (UriFormatException) { return uri.Split('?', '#')[0]; }
    }

    private static Dictionary<string, Microsoft.Extensions.Primitives.StringValues> Query(string uri)
    {
        try { return QueryHelpers.ParseQuery(new Uri(uri).Query); }
        catch (UriFormatException) { return []; }
    }

    private static bool Starts(string path, string prefix)
        => path.Equals(prefix, StringComparison.OrdinalIgnoreCase)
           || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
}
