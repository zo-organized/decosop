using Core.Application.Messaging;
using DecoSOP.Components.Library;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services.Library;
using Library.Application.Queries.GetItemDestinations;
using Library.Application.Queries.GetRetiredItems;
using Library.Domain;
using Microsoft.EntityFrameworkCore;

namespace DecoSOP.Services.Users;

/// <summary>A list as the header shows it.</summary>
public sealed record ListSummary(string Key, string Name, int Count, bool IsBuiltIn);

/// <summary>
/// One thing on a list, resolved to something that can be shown and linked to. <see cref="Where"/>
/// is the section it is in, with its area ("SOPs / Surgery / Forms"); lists are grouped by it.
/// </summary>
public sealed record ListEntry(string EntityType, int EntityId, string Title, string? Where, string Href, string Badge)
{
    /// <summary>The file or page was deleted after it was added; it can only be removed from the list.</summary>
    public bool Missing => Href.Length == 0;
}

/// <summary>
/// The current user's lists: Favorites (the long-standing star, stored on
/// <see cref="UserPreference"/>), To Review (every user has one), and any lists they add.
/// A list can hold LOCAL files and folders and ONLINE pages side by side.
/// </summary>
public class UserListService : IDisposable
{
    public const string FavoritesKey = "favorites";
    public const string ReviewKey = "review";
    public const string FavoritesName = "Favorites";
    public const string ReviewName = "To Review";
    public const int MaxNameLength = 40;

    private static readonly string[] FavoriteTypes =
        [ListEntity.SopCategory, ListEntity.SopFile, ListEntity.DocumentCategory, ListEntity.OfficeDocument, ListEntity.OnlinePage];

    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly IDbContextFactory<OnlineDbContext> _onlineFactory;
    private readonly UserPreferenceService _prefs;
    private readonly DataCacheService _cache;
    private readonly ClientIdentityService _identity;
    private readonly ContextMenuState _menuState;
    private readonly IQueryHandler<GetItemDestinationsQuery, IReadOnlyDictionary<ItemLocator, ItemTarget>> _destinations;
    private readonly LibraryLinks _links;
    private readonly IQueryHandler<GetRetiredItemsQuery, IReadOnlyCollection<ItemLocator>> _retired;
    private readonly SyncNotificationService _sync;

    public UserListService(IDbContextFactory<AppDbContext> dbFactory, IDbContextFactory<OnlineDbContext> onlineFactory,
        UserPreferenceService prefs, DataCacheService cache, ClientIdentityService identity, ContextMenuState menuState,
        IQueryHandler<GetItemDestinationsQuery, IReadOnlyDictionary<ItemLocator, ItemTarget>> destinations, LibraryLinks links,
        IQueryHandler<GetRetiredItemsQuery, IReadOnlyCollection<ItemLocator>> retired, SyncNotificationService sync)
    {
        _retired = retired;
        _sync = sync;
        // Retiring (or accepting) an SOP changes what the lists show: refresh the counts and the open list.
        _sync.OnReconciled += OnLibraryChanged;
        _destinations = destinations;
        _links = links;
        _dbFactory = dbFactory;
        _onlineFactory = onlineFactory;
        _prefs = prefs;
        _cache = cache;
        _identity = identity;
        _menuState = menuState;
        // A star clicked anywhere in the app changes the Favorites list too.
        _cache.FavoritesChanged += RaiseChanged;
    }

    /// <summary>Fires after any list in this browser changes, so the header, list column and buttons refresh.</summary>
    public event Action? Changed;

    private string Owner => _identity.ClientId;

    public async Task<List<ListSummary>> GetListsAsync()
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        await EnsureReviewListAsync(db);

        // The counts match what the lists show: retired SOPs are hidden there (spec §6.1).
        var hidden = await RetiredEntriesAsync();
        var favorites = (await db.UserPreferences.AsNoTracking()
                .Where(p => p.ClientId == Owner && p.IsFavorited && FavoriteTypes.Contains(p.EntityType))
                .Select(p => new { p.EntityType, p.EntityId }).ToListAsync())
            .Count(p => !hidden.Contains((p.EntityType, p.EntityId)));
        var lists = await db.UserLists.AsNoTracking()
            .Where(l => l.OwnerKey == Owner)
            .OrderByDescending(l => l.IsBuiltIn).ThenBy(l => l.SortOrder).ThenBy(l => l.Name)
            .Select(l => new { l.Id, l.Name, l.IsBuiltIn })
            .ToListAsync();
        var listIds = lists.Select(l => l.Id).ToList();
        var counts = (await db.UserListItems.AsNoTracking().Where(i => listIds.Contains(i.ListId))
                .Select(i => new { i.ListId, i.EntityType, i.EntityId }).ToListAsync())
            .Where(i => !hidden.Contains((i.EntityType, i.EntityId)))
            .GroupBy(i => i.ListId).ToDictionary(g => g.Key, g => g.Count());

        return [new ListSummary(FavoritesKey, FavoritesName, favorites, true),
                .. lists.Select(l => new ListSummary(l.IsBuiltIn ? ReviewKey : l.Id.ToString(), l.Name,
                    counts.GetValueOrDefault(l.Id), l.IsBuiltIn))];
    }

    /// <summary>The list's contents, newest first (favorites: folders first, then by title).</summary>
    public async Task<List<ListEntry>> GetItemsAsync(string key)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        List<(string Type, int Id)> refs;
        if (key == FavoritesKey)
        {
            refs = (await db.UserPreferences.AsNoTracking()
                    .Where(p => p.ClientId == Owner && p.IsFavorited && FavoriteTypes.Contains(p.EntityType))
                    .Select(p => new { p.EntityType, p.EntityId }).ToListAsync())
                .Select(p => (p.EntityType, p.EntityId)).ToList();
        }
        else
        {
            var list = await FindListAsync(db, key);
            if (list is null) return [];
            refs = (await db.UserListItems.AsNoTracking()
                    .Where(i => i.ListId == list.Id).OrderByDescending(i => i.AddedAt)
                    .Select(i => new { i.EntityType, i.EntityId }).ToListAsync())
                .Select(i => (i.EntityType, i.EntityId)).ToList();
        }

        var entries = await ResolveAsync(db, refs);
        return key == FavoritesKey
            ? entries.OrderBy(e => e.Badge == "FOLDER" ? 0 : 1).ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase).ToList()
            : entries;
    }

    /// <summary>Keys of the lists an item is on (for the "Lists" button's ticks).</summary>
    public async Task<HashSet<string>> GetMembershipAsync(string entityType, int entityId)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        var keys = new HashSet<string>();
        if (await db.UserPreferences.AnyAsync(p => p.ClientId == Owner && p.EntityType == entityType
                                                   && p.EntityId == entityId && p.IsFavorited))
            keys.Add(FavoritesKey);
        foreach (var l in await db.UserListItems
                     .Where(i => i.List.OwnerKey == Owner && i.EntityType == entityType && i.EntityId == entityId)
                     .Select(i => new { i.List.Id, i.List.IsBuiltIn }).ToListAsync())
            keys.Add(l.IsBuiltIn ? ReviewKey : l.Id.ToString());
        return keys;
    }

    /// <summary>Adds the item to the list, or takes it off if it is already there. Returns whether it is on now.</summary>
    public async Task<bool> ToggleAsync(string key, string entityType, int entityId)
    {
        bool isOn;
        if (key == FavoritesKey)
        {
            isOn = await _cache.RunExclusiveAsync(() => _prefs.ToggleFavoriteAsync(entityType, entityId));
            InvalidateFavorites(entityType);   // raises Changed through FavoritesChanged
            await _menuState.NotifyCategoryModified();   // the sidebar's Favorites section
            return isOn;
        }

        await using (var db = await _dbFactory.CreateDbContextAsync())
        {
            var list = await FindListAsync(db, key) ?? throw new InvalidOperationException("That list no longer exists.");
            var existing = await db.UserListItems.FirstOrDefaultAsync(i => i.ListId == list.Id
                                                                         && i.EntityType == entityType && i.EntityId == entityId);
            if (existing is null)
                db.UserListItems.Add(new UserListItem { ListId = list.Id, EntityType = entityType, EntityId = entityId, AddedAt = DateTime.UtcNow });
            else
                db.UserListItems.Remove(existing);
            await db.SaveChangesAsync();
            isOn = existing is null;
        }
        RaiseChanged();
        return isOn;
    }

    public async Task<string> CreateListAsync(string name)
    {
        name = CleanName(name);
        await using var db = await _dbFactory.CreateDbContextAsync();
        await EnsureNameFreeAsync(db, name, exceptId: null);
        var sort = await db.UserLists.Where(l => l.OwnerKey == Owner).MaxAsync(l => (int?)l.SortOrder) ?? 0;
        var list = new UserList { OwnerKey = Owner, Name = name, SortOrder = sort + 1, CreatedAt = DateTime.UtcNow };
        db.UserLists.Add(list);
        await db.SaveChangesAsync();
        RaiseChanged();
        return list.Id.ToString();
    }

    public async Task RenameListAsync(string key, string name)
    {
        name = CleanName(name);
        await using var db = await _dbFactory.CreateDbContextAsync();
        var list = await FindCustomListAsync(db, key);
        await EnsureNameFreeAsync(db, name, list.Id);
        list.Name = name;
        await db.SaveChangesAsync();
        RaiseChanged();
    }

    public async Task DeleteListAsync(string key)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        db.UserLists.Remove(await FindCustomListAsync(db, key));
        await db.SaveChangesAsync();
        RaiseChanged();
    }

    // ---- helpers ----

    /// <summary>List entries that stand for a retired SOP: its Word file or its (gone) page.</summary>
    private async Task<HashSet<(string, int)>> RetiredEntriesAsync()
        => (await _retired.HandleAsync(new GetRetiredItemsQuery()))
            .Where(i => i.Area == LibraryArea.Sops)
            .Select(i => (i.Ref.Origin == ItemOrigin.SyncedFile ? ListEntity.SopFile : ListEntity.OnlinePage, i.Ref.Id))
            .ToHashSet();

    private void RaiseChanged() => Changed?.Invoke();

    private Task OnLibraryChanged(SyncScope scope)
    {
        if (scope is SyncScope.OnlineSop or SyncScope.Sop) RaiseChanged();
        return Task.CompletedTask;
    }

    public void Dispose() => _sync.OnReconciled -= OnLibraryChanged;

    private void InvalidateFavorites(string entityType)
    {
        if (entityType is ListEntity.SopFile or ListEntity.SopCategory) _cache.InvalidateSopFavorites();
        else if (entityType is ListEntity.OfficeDocument or ListEntity.DocumentCategory) _cache.InvalidateDocFavorites();
        else RaiseChanged();   // ONLINE pages are not in the LOCAL cache
    }

    private async Task EnsureReviewListAsync(AppDbContext db)
    {
        if (await db.UserLists.AnyAsync(l => l.OwnerKey == Owner && l.IsBuiltIn)) return;
        db.UserLists.Add(new UserList { OwnerKey = Owner, Name = ReviewName, IsBuiltIn = true, CreatedAt = DateTime.UtcNow });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); }   // another tab created it at the same moment
    }

    private Task<UserList?> FindListAsync(AppDbContext db, string key)
        => key == ReviewKey
            ? db.UserLists.FirstOrDefaultAsync(l => l.OwnerKey == Owner && l.IsBuiltIn)
            : int.TryParse(key, out var id)
                ? db.UserLists.FirstOrDefaultAsync(l => l.OwnerKey == Owner && l.Id == id)
                : Task.FromResult<UserList?>(null);

    private async Task<UserList> FindCustomListAsync(AppDbContext db, string key)
    {
        var list = await FindListAsync(db, key) ?? throw new InvalidOperationException("That list no longer exists.");
        if (list.IsBuiltIn) throw new InvalidOperationException($"\"{list.Name}\" is built in and cannot be changed.");
        return list;
    }

    private async Task EnsureNameFreeAsync(AppDbContext db, string name, int? exceptId)
    {
        if (name.Equals(FavoritesName, StringComparison.OrdinalIgnoreCase)
            || await db.UserLists.AnyAsync(l => l.OwnerKey == Owner && l.Name == name && l.Id != exceptId))
            throw new InvalidOperationException($"You already have a list called \"{name}\".");
    }

    private static string CleanName(string? name)
    {
        name = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0) throw new ArgumentException("Enter a name for the list.");
        if (name.Length > MaxNameLength) throw new ArgumentException($"List names can be at most {MaxNameLength} characters.");
        return name;
    }

    /// <summary>Looks every reference up in its own table, keeping the given order.</summary>
    /// <summary>
    /// Resolves list entries in a fixed number of reads. Every entry opens where browsing would
    /// open it (the Library's destination rule, spec §6.2): an Official SOP's Word file opens its
    /// page, an unaccepted working copy opens its Word original. A folder selects its section.
    /// </summary>
    private async Task<List<ListEntry>> ResolveAsync(AppDbContext db, List<(string Type, int Id)> refs)
    {
        List<int> Ids(string type) => refs.Where(r => r.Type == type).Select(r => r.Id).ToList();
        var found = new Dictionary<(string, int), ListEntry>();
        var locators = new Dictionary<(string, int), ItemLocator>();
        if (refs.Count == 0) return [];

        var sopFolders = FolderPaths.Build(await db.SopCategories.AsNoTracking()
            .Select(c => new FolderPaths.Row(c.Id, c.ParentId, c.Name)).ToListAsync());
        var docFolders = FolderPaths.Build(await db.DocumentCategories.AsNoTracking()
            .Select(c => new FolderPaths.Row(c.Id, c.ParentId, c.Name)).ToListAsync());

        var sopIds = Ids(ListEntity.SopFile);
        foreach (var f in await db.SopFiles.AsNoTracking().Where(f => sopIds.Contains(f.Id))
                     .Select(f => new { f.Id, f.Title, f.FileName, f.CategoryId }).ToListAsync())
        {
            found[(ListEntity.SopFile, f.Id)] = new(ListEntity.SopFile, f.Id, f.Title,
                Where(LibraryArea.Sops, sopFolders.GetValueOrDefault(f.CategoryId)), "", SopFileService.GetFileExtension(f.FileName));
            locators[(ListEntity.SopFile, f.Id)] = new(LibraryArea.Sops, new ItemRef(ItemOrigin.SyncedFile, f.Id));
        }

        var docIds = Ids(ListEntity.OfficeDocument);
        foreach (var d in await db.OfficeDocuments.AsNoTracking().Where(d => docIds.Contains(d.Id))
                     .Select(d => new { d.Id, d.Title, d.FileName, d.CategoryId }).ToListAsync())
        {
            found[(ListEntity.OfficeDocument, d.Id)] = new(ListEntity.OfficeDocument, d.Id, d.Title,
                Where(LibraryArea.Docs, docFolders.GetValueOrDefault(d.CategoryId)), "", SopFileService.GetFileExtension(d.FileName));
            locators[(ListEntity.OfficeDocument, d.Id)] = new(LibraryArea.Docs, new ItemRef(ItemOrigin.SyncedFile, d.Id));
        }

        foreach (var (type, area, folders) in new[]
                 {
                     (ListEntity.SopCategory, LibraryArea.Sops, sopFolders),
                     (ListEntity.DocumentCategory, LibraryArea.Docs, docFolders),
                 })
            foreach (var id in Ids(type))
                if (folders.TryGetValue(id, out var path))
                    found[(type, id)] = new(type, id, path.Name, Where(area, path.Parent),
                        LibraryLinks.SectionHref(new SectionKey(area, path)), "FOLDER");

        var pageIds = Ids(ListEntity.OnlinePage);
        if (pageIds.Count > 0)
        {
            await using var online = await _onlineFactory.CreateDbContextAsync();
            var pages = await online.Pages.AsNoTracking().Where(p => pageIds.Contains(p.Id) && p.DeletedAt == null)
                .Select(p => new { p.Id, p.Title, p.Module, p.SectionId }).ToListAsync();
            var sections = FolderPaths.Build(await online.Sections.AsNoTracking()
                .Select(s => new FolderPaths.Row(s.Id, s.ParentId, s.Name)).ToListAsync());
            foreach (var p in pages)
            {
                var area = p.Module == OnlineModule.Doc ? LibraryArea.Docs : LibraryArea.Sops;
                found[(ListEntity.OnlinePage, p.Id)] = new(ListEntity.OnlinePage, p.Id, p.Title,
                    Where(area, p.SectionId is int sid ? sections.GetValueOrDefault(sid) : SectionPath.Root), "", "ONLINE");
                locators[(ListEntity.OnlinePage, p.Id)] = new(area, new ItemRef(ItemOrigin.BinderPage, p.Id));
            }
        }

        // A retired SOP's page is gone from the Binder, but the entry still names it: ask about
        // every page entry, so a retired one is recognised rather than shown as missing.
        foreach (var id in pageIds)
            locators.TryAdd((ListEntity.OnlinePage, id), new(LibraryArea.Sops, new ItemRef(ItemOrigin.BinderPage, id)));

        var destinations = await _destinations.HandleAsync(new GetItemDestinationsQuery(locators.Values.ToList()));
        var retired = new HashSet<(string, int)>();
        foreach (var (key, locator) in locators)
        {
            var target = destinations[locator];
            if (!LibraryItemRules.IsListed(target)) retired.Add(key);
            else if (found.TryGetValue(key, out var entry)) found[key] = entry with { Href = _links.Href(target) };
        }

        // Retired SOPs are hidden from lists (spec §6.1). The entry itself is kept, not rewritten
        // or deleted (D12, D14): an old link to it shows the retired notice.
        return refs.Where(r => !retired.Contains(r))
            .Select(r => found.TryGetValue(r, out var e)
                ? e
                : new ListEntry(r.Type, r.Id, "(no longer available)", null, "", ""))
            .ToList();
    }

    /// <summary>"SOPs / Surgery / Forms": the area, then the section path.</summary>
    private static string Where(LibraryArea area, SectionPath? path)
    {
        var areaName = area == LibraryArea.Docs ? "Docs" : "SOPs";
        return path is null || path.IsRoot ? areaName : $"{areaName} / {path}";
    }
}
