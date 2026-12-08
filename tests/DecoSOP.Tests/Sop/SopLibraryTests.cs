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
/// Readers are sent to the official copy (spec §6.2) while the accepted Word original is in the
/// catalog; legacy Favorites and list entries are not carried over after archiving.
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
        await _b.SyncAsync();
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

    [Fact]
    public async Task WhileTheAcceptedOriginalIsInTheCatalog_OpeningItLeadsToThePage_EvenAfterItIsEditedInWord()
    {
        var (catalogId, pageId, _) = await AcceptedFromRealFileAsync();
        var identity = _b.Identity();
        var lists = _b.Lists(identity);
        await AddOldWordFileEntryAsync(lists, identity, UserListService.ReviewKey, catalogId);

        // Someone edits the Word file after acceptance: the Binder page stays official (§6.6).
        await File.WriteAllBytesAsync(Full(RelPath), SopBinder.Docx("edited in Word"));
        await _b.SyncAsync();

        Assert.Equal(pageId, (await _b.Lookup.ForSourceAsync(catalogId))!.PageId);   // /sops/{id} shows "now lives in the Binder"
        // The list entry links straight to the page, the same link browsing and search give (spec §7.2).
        Assert.Equal($"/online/sops/page/{pageId}", Assert.Single(await lists.GetItemsAsync(UserListService.ReviewKey)).Href);
        Assert.Equal(SopState.Official, (await _b.Reader.GetByPageIdAsync(pageId))!.State);
    }

    [Fact]
    public async Task AfterArchiving_TheSyncRemovesTheFilesFavorite_AndAnOldToReviewEntryShowsAsMissing()
    {
        // Documented behaviour (spec §6.2): legacy stars and list entries are not carried over.
        var (catalogId, pageId, _) = await AcceptedFromRealFileAsync();
        var identity = _b.Identity();
        var lists = _b.Lists(identity);
        await AddOldWordFileEntryAsync(lists, identity, UserListService.FavoritesKey, catalogId);
        await AddOldWordFileEntryAsync(lists, identity, UserListService.ReviewKey, catalogId);

        File.Delete(Full(RelPath));
        Assert.Equal(1, (await _b.SyncAsync()).Removed);

        Assert.Empty(await lists.GetItemsAsync(UserListService.FavoritesKey));
        Assert.True(Assert.Single(await lists.GetItemsAsync(UserListService.ReviewKey)).Missing);

        // Staff remove the old entry and add the Binder page instead.
        Assert.False(await lists.ToggleAsync(UserListService.ReviewKey, ListEntity.SopFile, catalogId));
        Assert.True(await lists.ToggleAsync(UserListService.ReviewKey, ListEntity.OnlinePage, pageId));
        Assert.True(await lists.ToggleAsync(UserListService.FavoritesKey, ListEntity.OnlinePage, pageId));
        foreach (var key in new[] { UserListService.FavoritesKey, UserListService.ReviewKey })
            Assert.Equal(OfficialCopyLookup.PageHref(pageId), Assert.Single(await lists.GetItemsAsync(key)).Href);
    }

    [Fact]
    public async Task AFileThatStaysInPlace_KeepsItsFavorite()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full("Dept/Form.docx"))!);
        await File.WriteAllBytesAsync(Full("Dept/Form.docx"), SopBinder.Docx("form"));
        await _b.SyncAsync();
        var fileId = (await _b.CatalogFileAsync("Dept/Form.docx")).Id;
        var lists = _b.Lists(_b.Identity());
        Assert.True(await lists.ToggleAsync(UserListService.FavoritesKey, ListEntity.SopFile, fileId));

        await _b.SyncAsync();
        Assert.Equal($"/sops/{fileId}", Assert.Single(await lists.GetItemsAsync(UserListService.FavoritesKey)).Href);
    }

    [Fact]
    public async Task SamePathDifferentFile_GetsANewIdAndOpensNormally()
    {
        var (catalogId, pageId, _) = await AcceptedFromRealFileAsync();
        File.Delete(Full(RelPath));
        await _b.SyncAsync();
        await File.WriteAllBytesAsync(Full(RelPath), SopBinder.Docx("An unrelated document"));
        await _b.SyncAsync();

        var newId = (await _b.CatalogFileAsync(RelPath)).Id;
        Assert.NotEqual(catalogId, newId);
        Assert.Null(await _b.Lookup.ForSourceAsync(newId));   // opens as an ordinary file
        Assert.Equal(pageId, (await _b.Lookup.ForSourceAsync(catalogId))!.PageId);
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
}
