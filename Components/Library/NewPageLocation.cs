using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>
/// Where the new-page editor's "Save in" starts: the Binder section at the selected section's
/// full path, in the same area. If the Binder has no section there yet, the editor starts at the
/// top level and says so; it never creates a section just because the editor was opened.
/// </summary>
public static class NewPageLocation
{
    /// <summary>The Binder section ID to pre-select, or null for the top level.</summary>
    public static int? For(SectionKey? selected, LibraryArea editorArea, IEnumerable<(int Id, IReadOnlyList<string> Names)> binderSections)
    {
        if (selected is not { } key || key.Area != editorArea || key.Path.IsRoot) return null;
        foreach (var (id, names) in binderSections)
            if (names.Count > 0 && names.All(n => !string.IsNullOrWhiteSpace(n)) && SectionPath.Of(names) == key.Path)
                return id;
        return null;
    }

    /// <summary>The note shown when the selected section has no Binder section yet, or null.</summary>
    public static string? MissingNote(SectionKey? selected, LibraryArea editorArea, int? found)
        => found is null && selected is { } key && key.Area == editorArea && !key.Path.IsRoot
            ? $"There is no Binder section \"{key.Path}\" yet, so this page will be saved at the top level unless you choose a place."
            : null;
}
