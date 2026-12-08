using DecoSOP.Services;
using Library.Domain;

namespace DecoSOP.Components.Library;

/// <summary>How a synced folder looks for the current profile: its colour, and whether it is pinned or a Favorite.</summary>
public sealed record FolderLook(string? Color, bool Pinned, bool Favorited)
{
    public static FolderLook Plain { get; } = new(null, false, false);
}

/// <summary>The current profile's folder colours, pins and Favorites, keyed by catalog folder ID.</summary>
public interface IFolderLooks
{
    Task<IReadOnlyDictionary<int, FolderLook>> ForAreaAsync(LibraryArea area);
}

/// <summary>Reads them from the existing per-profile preferences (unchanged by the Library).</summary>
public sealed class FolderLooks(DataCacheService cache) : IFolderLooks
{
    public async Task<IReadOnlyDictionary<int, FolderLook>> ForAreaAsync(LibraryArea area)
    {
        var prefs = area == LibraryArea.Docs ? await cache.GetDocCategoryPrefsAsync() : await cache.GetSopCategoryPrefsAsync();
        return prefs.ToDictionary(p => p.Key, p => new FolderLook(p.Value.Color, p.Value.IsPinned, p.Value.IsFavorited));
    }
}
