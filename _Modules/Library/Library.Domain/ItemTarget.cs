namespace Library.Domain;

/// <summary>
/// Where opening an item, or one of its actions, takes staff. Decided from stored state only
/// (the SOP record and the file's type), never from the screen it was opened from, so browsing,
/// search and lists all agree. The host turns a target into a link.
/// </summary>
public abstract record ItemTarget;

/// <summary>Read a Binder page.</summary>
public sealed record PageTarget(LibraryArea Area, int PageId) : ItemTarget;

/// <summary>The Binder page editor (every save of an Official SOP goes through the Sop module).</summary>
public sealed record PageEditorTarget(LibraryArea Area, int PageId) : ItemTarget;

/// <summary>The file viewer for a synced file.</summary>
public sealed record FileTarget(LibraryArea Area, int FileId) : ItemTarget;

/// <summary>Open a synced file in its desktop Office app (the existing Office link).</summary>
public sealed record OfficeAppTarget(LibraryArea Area, int FileId, string FileName, string RelativePath, OfficeApp App) : ItemTarget;

/// <summary>An unaccepted import with no Word original to open: only Review imports can show it.</summary>
public sealed record ReviewImportsTarget : ItemTarget
{
    public static ReviewImportsTarget Instance { get; } = new();
}

/// <summary>
/// A retired SOP (spec §6.1): its page and its Word original are out of use. Browsing, search and
/// lists leave it out; an old link or bookmark to it shows "This SOP is retired" and never the
/// Word content or an Office link, even while the Word file is still on disk and in the catalog.
/// </summary>
public sealed record RetiredSopTarget(LibraryArea Area, ItemRef Item) : ItemTarget;

public enum OfficeApp
{
    Word,
    Excel,
    PowerPoint,
}
