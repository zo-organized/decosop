using DecoSOP.Services.Users;

namespace DecoSOP.Components.Library;

/// <summary>A section's entries on an open list.</summary>
public sealed record ListGroupRow(string Section, IReadOnlyList<ListEntry> Entries);

/// <summary>
/// An open list (Favorites, To Review or a custom list) in the middle column, grouped by section
/// (spec §7.1). Its entries link where browsing would open them. Changes to the list go through
/// <see cref="UserListService"/>; the view only asks for names and confirmations.
/// </summary>
public sealed class ListPanelViewModel
{
    public const string MissingGroup = "No longer available";

    private readonly UserListService lists;

    public ListPanelViewModel(UserListService lists)
    {
        this.lists = lists;
        lists.Changed += () => Changed?.Invoke();
    }

    /// <summary>Fires after any of the profile's lists changed in this browser.</summary>
    public event Action? Changed;

    public string? Key { get; private set; }
    public ListSummary? Summary { get; private set; }
    public IReadOnlyList<ListEntry>? Entries { get; private set; }

    public bool IsLoading => Entries is null;
    public bool Exists => Summary is not null;
    public bool CanRenameOrDelete => Summary is { IsBuiltIn: false };
    public bool IsFavorites => Key == UserListService.FavoritesKey;

    public async Task LoadAsync(string key, bool reload = false)
    {
        if (!reload && key == Key && Entries is not null) return;
        if (key != Key) Entries = null;
        Key = key;
        Summary = (await lists.GetListsAsync()).FirstOrDefault(l => l.Key == key);
        Entries = Summary is null ? [] : await lists.GetItemsAsync(key);
    }

    /// <summary>Entries grouped by their section, sections in name order; a list's own order is kept inside each.</summary>
    public IReadOnlyList<ListGroupRow> Groups
        => (Entries ?? [])
            .GroupBy(e => e.Missing ? MissingGroup : e.Where ?? "")
            .OrderBy(g => g.Key == MissingGroup)
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ListGroupRow(g.Key, g.ToList()))
            .ToList();

    public Task RemoveAsync(ListEntry entry) => lists.ToggleAsync(Key!, entry.EntityType, entry.EntityId);

    public Task RenameAsync(string name) => lists.RenameListAsync(Key!, name);

    public Task DeleteAsync() => lists.DeleteListAsync(Key!);
}
