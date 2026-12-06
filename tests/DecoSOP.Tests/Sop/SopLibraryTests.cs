using System.Text.RegularExpressions;
using DecoSOP.Models;
using DecoSOP.Services;
using DecoSOP.Services.Library;
using DecoSOP.Services.Users;
using Microsoft.EntityFrameworkCore;
using Sop.Application;
using Sop.Application.Abstractions;
using Sop.Application.Commands.AcceptImportedSop;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// Readers are always sent to the official copy (spec §6.2): lists, stars, the Word file's own
/// address, and the folder sync's handling of an archived original's Favorites.
/// </summary>
public sealed class SopLibraryTests : IDisposable
{
    private const string RelPath = "Dept/Sterilization.docx";
    private readonly SopBinder _b = new();

    public void Dispose() => _b.Dispose();

    private string Full(string rel) => Path.Combine(_b.Root, rel.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>A catalogued Word original, imported and accepted against its real bytes.</summary>
    private async Task<(int CatalogId, int PageId, int SopId)> AcceptedFromRealFileAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(RelPath))!);
        var bytes = SopBinder.Docx("Sterilization steps");
        await File.WriteAllBytesAsync(Full(RelPath), bytes);
        await _b.SyncAsync(_b.KeepPolicy);
        var catalogId = (await _b.CatalogFileAsync(RelPath)).Id;

        var imported = await _b.ImportAsync("Sterilization SOP", "<p>steps</p>", catalogId, SourceHash.Of(bytes));
        var accepted = await _b.Accept.HandleAsync(new AcceptImportedSopCommand(imported.SopId!.Value, "Pat"));
        Assert.Equal(SopOutcome.Ok, accepted.Outcome);
        return (catalogId, imported.Page!.PageId, imported.SopId!.Value);
    }

    /// <summary>An entry made before the SOP was accepted: it points at the Word file.</summary>
    private async Task AddOldWordFileEntryAsync(UserListService lists, ClientIdentityService identity, string key, int catalogId)
    {
        await lists.GetListsAsync();   // as the header does: creates this owner's To Review
        await using var db = _b.CatalogDb.CreateDbContext();
        if (key == UserListService.FavoritesKey)
            db.UserPreferences.Add(new UserPreference { ClientId = identity.ClientId, EntityType = ListEntity.SopFile, EntityId = catalogId, IsFavorited = true });
        else
        {
            var review = await db.UserLists.SingleAsync(l => l.OwnerKey == identity.ClientId && l.IsBuiltIn);
            db.UserListItems.Add(new UserListItem { ListId = review.Id, EntityType = ListEntity.SopFile, EntityId = catalogId, AddedAt = DateTime.UtcNow });
        }
        await db.SaveChangesAsync();
    }

    private async Task<int> FavoritePrefsAsync(string type, int id)
    {
        await using var db = _b.CatalogDb.CreateDbContext();
        return await db.UserPreferences.CountAsync(p => p.EntityType == type && p.EntityId == id && p.IsFavorited);
    }

    [Fact]
    public async Task AfterArchiving_FavoritesAndToReviewStillListTheSop_OpenThePage_AndTheStarTreatsBothIdentitiesAsOne()
    {
        var (catalogId, pageId, _) = await AcceptedFromRealFileAsync();
        var identity = _b.Identity();
        var lists = _b.Lists(identity);
        // Starred and put on To Review back when it was a Word file.
        await AddOldWordFileEntryAsync(lists, identity, UserListService.ReviewKey, catalogId);
        await AddOldWordFileEntryAsync(lists, identity, UserListService.FavoritesKey, catalogId);

        // Archive: the Word original leaves the synced folder; the sync removes it from the catalog.
        File.Delete(Full(RelPath));
        var pass = await _b.SyncAsync(_b.KeepPolicy);
        Assert.Equal(1, pass.Removed);
        Assert.Equal(1, await FavoritePrefsAsync(ListEntity.SopFile, catalogId));   // the move did not delete the Favorite

        foreach (var key in new[] { UserListService.FavoritesKey, UserListService.ReviewKey })
        {
            var entry = Assert.Single(await lists.GetItemsAsync(key));
            Assert.Equal(("Sterilization SOP", OfficialCopyLookup.PageHref(pageId), false), (entry.Title, entry.Href, entry.Missing));

            // One click further, on the page: the star / tick is on.
            Assert.Contains(key, await lists.GetMembershipAsync(ListEntity.OnlinePage, pageId));

            // Turn it off: the entry disappears (both identities removed).
            Assert.False(await lists.ToggleAsync(key, ListEntity.OnlinePage, pageId));
            Assert.Empty(await lists.GetItemsAsync(key));
            Assert.DoesNotContain(key, await lists.GetMembershipAsync(ListEntity.OnlinePage, pageId));

            // Turn it on again: it appears exactly once.
            Assert.True(await lists.ToggleAsync(key, ListEntity.OnlinePage, pageId));
            var again = Assert.Single(await lists.GetItemsAsync(key));
            Assert.Equal(OfficialCopyLookup.PageHref(pageId), again.Href);
        }
        Assert.Equal(0, await FavoritePrefsAsync(ListEntity.SopFile, catalogId));
        Assert.Equal(1, await FavoritePrefsAsync(ListEntity.OnlinePage, pageId));
    }

    [Fact]
    public async Task SyncFailSafe_LookupDownKeepsTheFavorite_LaterPassStillKeepsIt_ThenItCanBeUnstarred()
    {
        var (catalogId, pageId, _) = await AcceptedFromRealFileAsync();
        // A plain Word file (not an SOP) removed in the same pass, also starred.
        await File.WriteAllBytesAsync(Full("Dept/Old form.docx"), SopBinder.Docx("old"));
        await _b.SyncAsync(_b.KeepPolicy);
        var plainId = (await _b.CatalogFileAsync("Dept/Old form.docx")).Id;
        var identity = _b.Identity();
        await using (var db = _b.CatalogDb.CreateDbContext())
        {
            db.UserPreferences.Add(new UserPreference { ClientId = identity.ClientId, EntityType = ListEntity.SopFile, EntityId = catalogId, IsFavorited = true });
            db.UserPreferences.Add(new UserPreference { ClientId = identity.ClientId, EntityType = ListEntity.SopFile, EntityId = plainId, IsFavorited = true });
            await db.SaveChangesAsync();
        }

        File.Delete(Full(RelPath));
        File.Delete(Full("Dept/Old form.docx"));
        await _b.SyncAsync(new UnavailablePolicy());   // the Binder lookup is down
        Assert.Equal(1, await FavoritePrefsAsync(ListEntity.SopFile, catalogId));
        Assert.Equal(1, await FavoritePrefsAsync(ListEntity.SopFile, plainId));   // kept too: a failed lookup erases nothing

        await _b.SyncAsync(_b.KeepPolicy);              // the lookup is back
        Assert.Equal(1, await FavoritePrefsAsync(ListEntity.SopFile, catalogId));   // still kept
        Assert.Equal(0, await FavoritePrefsAsync(ListEntity.SopFile, plainId));     // asked again, and cleaned up now

        var lists = _b.Lists(identity);
        Assert.Equal(OfficialCopyLookup.PageHref(pageId), Assert.Single(await lists.GetItemsAsync(UserListService.FavoritesKey)).Href);
        Assert.False(await lists.ToggleAsync(UserListService.FavoritesKey, ListEntity.OnlinePage, pageId));
        Assert.Empty(await lists.GetItemsAsync(UserListService.FavoritesKey));
    }

    [Fact]
    public async Task SamePathDifferentFile_GetsANewIdAndOpensNormally_TheOldFavoriteStillOpensThePage()
    {
        var (catalogId, pageId, _) = await AcceptedFromRealFileAsync();
        var identity = _b.Identity();
        var lists = _b.Lists(identity);
        await AddOldWordFileEntryAsync(lists, identity, UserListService.FavoritesKey, catalogId);

        File.Delete(Full(RelPath));
        await _b.SyncAsync(_b.KeepPolicy);
        await File.WriteAllBytesAsync(Full(RelPath), SopBinder.Docx("An unrelated document"));
        await _b.SyncAsync(_b.KeepPolicy);

        var newId = (await _b.CatalogFileAsync(RelPath)).Id;
        Assert.NotEqual(catalogId, newId);
        Assert.Null(await _b.Lookup.ForSourceAsync(newId));              // opens as an ordinary file
        Assert.Equal(pageId, (await _b.Lookup.ForSourceAsync(catalogId))!.PageId);   // the old ID still means the SOP
        Assert.Equal(OfficialCopyLookup.PageHref(pageId), Assert.Single(await lists.GetItemsAsync(UserListService.FavoritesKey)).Href);
    }

    [Fact]
    public async Task AnOfficialSopsWordFile_ItsListEntriesAndItsAddressOpenThePage_EvenAfterTheWordFileIsEdited()
    {
        var (catalogId, pageId, _) = await AcceptedFromRealFileAsync();
        var identity = _b.Identity();
        var lists = _b.Lists(identity);
        await AddOldWordFileEntryAsync(lists, identity, UserListService.ReviewKey, catalogId);

        // Someone edits the Word file after acceptance: the Binder page stays official.
        await File.WriteAllBytesAsync(Full(RelPath), SopBinder.Docx("edited in Word"));
        await _b.SyncAsync(_b.KeepPolicy);

        Assert.Equal(pageId, (await _b.Lookup.ForSourceAsync(catalogId))!.PageId);   // /sops/{id} shows "now lives in the Binder"
        Assert.Equal(OfficialCopyLookup.PageHref(pageId), Assert.Single(await lists.GetItemsAsync(UserListService.ReviewKey)).Href);
        Assert.Equal(SopState.Official, (await _b.Reader.GetByPageIdAsync(pageId))!.State);
    }

    [Fact]
    public async Task UnacceptedWorkingCopiesAreHiddenFromBrowsing_AndListsOpenTheWordOriginal()
    {
        var imported = await _b.ImportAsync("Waiting", catalogId: 42, sectionId: null);
        var official = await _b.OfficialAsync("Official one", catalogId: 43);
        var lists = _b.Lists(_b.Identity());
        await lists.GetListsAsync();
        await lists.ToggleAsync(UserListService.ReviewKey, ListEntity.OnlinePage, imported.Page!.PageId);

        Assert.Null(await _b.Lookup.ForSourceAsync(42));   // the Word file opens normally
        Assert.Equal("/sops/42", Assert.Single(await lists.GetItemsAsync(UserListService.ReviewKey)).Href);

        var tree = await _b.Lookup.WithoutWorkingCopiesAsync(await _b.Binder.GetTreeAsync(OnlineModule.Sop));
        Assert.Equal([official.PageId], tree.RootPages.Select(p => p.Id));
    }

    [Fact]
    public void NoScreenWritesPagesDirectly()
    {
        // Every page change a screen makes goes through LibraryPageWriter, which sends SOP pages
        // through the Sop commands (spec §6.3, §8.2). Screens may still READ through the Binder.
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DecoSOP.sln"))) root = Path.GetDirectoryName(root)!;
        var writes = new Regex(@"\b(CreatePageAsync|SavePageAsync|RestoreVersionAsync|DeletePageAsync)\b");
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "Components"), "*.razor", SearchOption.AllDirectories)
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, i, line)))
            .Where(x => writes.IsMatch(x.line))
            .Select(x => $"{Path.GetRelativePath(root, x.f)}:{x.i + 1}: {x.line.Trim()}")
            .ToList();
        Assert.Empty(offenders);
    }

    private sealed class UnavailablePolicy : IRemovedFileReferencePolicy
    {
        public Task<IReadOnlySet<int>> KeepReferencesAsync(string fileEntityType, IReadOnlyCollection<int> removedFileIds, CancellationToken ct)
            => throw new Microsoft.Data.Sqlite.SqliteException("unable to open database file", 14);
    }
}
