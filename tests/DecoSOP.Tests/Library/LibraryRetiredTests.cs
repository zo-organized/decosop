using DecoSOP.Components.Library;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services;
using DecoSOP.Services.Search;
using DecoSOP.Services.Users;
using DecoSOP.Tests.Sop;
using Library.Application.Queries.GetItemDestinations;
using Library.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Sop.Application.Commands.RetireSop;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>
/// Retired SOPs on a real catalog, Binder and search index (SQLite), with the Word original still
/// on disk and in the catalog: hidden from browsing, search and lists, and an old link to the page
/// or the file says "This SOP is retired" without any way to the Word content.
/// </summary>
public sealed class LibraryRetiredTests : IAsyncLifetime
{
    private LibraryScene _s = null!;
    private ClientIdentityService _identity = null!;
    private UserListService _lists = null!;

    public async Task InitializeAsync()
    {
        _s = await LibraryScene.CreateAsync();

        // Someone had the SOP on their lists before it was retired: the Word file in Favorites, the page on To Review.
        _identity = _s.B.Identity();
        _lists = _s.B.Lists(_identity);
        await _lists.GetListsAsync();
        await _lists.ToggleAsync(UserListService.FavoritesKey, ListEntity.SopFile, _s.AcceptedFile);
        await _lists.ToggleAsync(UserListService.ReviewKey, ListEntity.OnlinePage, _s.AcceptedPage);
        await _lists.ToggleAsync(UserListService.ReviewKey, ListEntity.SopFile, _s.Workbook);

        var retired = await _s.B.Retire.HandleAsync(new RetireSopCommand(_s.AcceptedPage, "Pat"));
        Assert.True(retired.Succeeded, retired.Message);
    }

    public Task DisposeAsync() { _s.Dispose(); return Task.CompletedTask; }

    private string WordPath => Path.Combine(_s.B.Root, "Surgery", "Sterilization.docx");

    [Fact]
    public async Task TheWordFileIsStillOnDiskAndInTheCatalog_ButBrowsingLeavesTheSopOut()
    {
        Assert.True(File.Exists(WordPath));
        await _s.B.SyncAsync();
        Assert.Equal(_s.AcceptedFile, (await _s.B.CatalogFileAsync("Surgery/Sterilization.docx")).Id);

        var surgery = await _s.ContentsAsync(LibraryScene.Surgery);
        Assert.DoesNotContain(surgery.Items, i => i.Ref == new ItemRef(ItemOrigin.SyncedFile, _s.AcceptedFile));
        Assert.DoesNotContain(surgery.Items, i => i.Ref == new ItemRef(ItemOrigin.BinderPage, _s.AcceptedPage));
        Assert.Equal(["Consent log", "Hand hygiene"], surgery.Items.Select(i => i.Title).Order());

        // The SOPs start page and the old category page filter with the same set.
        Assert.Equal([_s.AcceptedFile], await _s.B.RetiredCheck.RetiredSopFileIdsAsync());
    }

    [Fact]
    public async Task SearchLeavesItOut_InTheCountAndTheFacetsToo()
    {
        var searchDb = new SearchDb(Path.Combine(_s.B.Dir, "search.db"), NullLogger<SearchDb>.Instance);
        await searchDb.EnsureCreatedAsync();
        var index = new SearchIndexService(searchDb, NullLogger<SearchIndexService>.Instance);
        async Task Index(string module, int id, string title)
            => await index.UpsertAsync(new SearchDocument(module, id, title, "Surgery", $"{title}.docx", "autoclave cycle"), "test", "Indexed", null);
        await Index(SearchDb.ModuleSop, _s.AcceptedFile, "Sterilization");          // still indexed from before
        await Index(SearchDb.ModuleOnlineSop, _s.AcceptedPage, "Sterilization");
        await Index(SearchDb.ModuleSop, _s.WaitingFile, "Hand hygiene");

        var hidden = await _s.B.HitLinks.HiddenAsync();
        var found = await index.SearchAsync("autoclave", exclude: hidden);

        var hit = Assert.Single(found.Hits);
        Assert.Equal((SearchDb.ModuleSop, _s.WaitingFile), (hit.Module, hit.FileId));
        Assert.Equal(1, found.TotalCount);
        Assert.Equal(1, found.CountsByModule.Values.Sum());
        Assert.Equal(3, (await index.SearchAsync("autoclave")).TotalCount);   // nothing removed from the index itself
    }

    [Fact]
    public async Task ListsLeaveItOut_ButKeepTheEntries()
    {
        Assert.Empty(await _lists.GetItemsAsync(UserListService.FavoritesKey));
        Assert.Equal(["Consent log"], (await _lists.GetItemsAsync(UserListService.ReviewKey)).Select(e => e.Title));

        var counts = (await _lists.GetListsAsync()).ToDictionary(l => l.Key, l => l.Count);
        Assert.Equal((0, 1), (counts[UserListService.FavoritesKey], counts[UserListService.ReviewKey]));

        // D12, D14: the entries are not rewritten or deleted.
        await using var db = _s.B.CatalogDb.CreateDbContext();
        Assert.True(await db.UserPreferences.AnyAsync(p => p.EntityType == ListEntity.SopFile && p.EntityId == _s.AcceptedFile && p.IsFavorited));
        Assert.True(await db.UserListItems.AnyAsync(i => i.EntityType == ListEntity.OnlinePage && i.EntityId == _s.AcceptedPage));
    }

    [Fact]
    public async Task ListsRefreshWhenAnSopChanges_SoTheCountsDropAtOnce()
    {
        var raised = 0;
        _lists.Changed += () => raised++;
        await _s.B.Sync.NotifyAsync(SyncScope.OnlineSop);   // what retiring an SOP sends
        await _s.B.Sync.NotifyAsync(SyncScope.Doc);
        Assert.Equal(1, raised);
        _lists.Dispose();
        await _s.B.Sync.NotifyAsync(SyncScope.OnlineSop);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task OldLinksToTheFileOrThePage_ShowTheRetiredNotice_AndNoOfficeLink()
    {
        var check = _s.B.RetiredCheck;
        Assert.True(await check.IsRetiredFileAsync(LibraryArea.Sops, _s.AcceptedFile));   // /sops/{id} and its download/preview
        Assert.True(await check.IsRetiredPageAsync(LibraryArea.Sops, _s.AcceptedPage));   // /online/sops/page/{id} and /edit
        Assert.False(await check.IsRetiredFileAsync(LibraryArea.Sops, _s.WaitingFile));
        Assert.False(await check.IsRetiredFileAsync(LibraryArea.Sops, _s.Workbook));
        Assert.False(await check.IsRetiredFileAsync(LibraryArea.Docs, _s.AcceptedFile));  // Docs IDs are another catalog

        // Wherever it is asked from, it leads to its own address (which shows the notice), never to Word.
        ItemLocator File(int id) => new(LibraryArea.Sops, new ItemRef(ItemOrigin.SyncedFile, id));
        ItemLocator Page(int id) => new(LibraryArea.Sops, new ItemRef(ItemOrigin.BinderPage, id));
        var dest = await _s.B.Destinations.HandleAsync(new GetItemDestinationsQuery([File(_s.AcceptedFile), Page(_s.AcceptedPage)]));
        Assert.Equal($"/sops/{_s.AcceptedFile}", _s.B.Links.Href(dest[File(_s.AcceptedFile)]));
        Assert.Equal($"/online/sops/page/{_s.AcceptedPage}", _s.B.Links.Href(dest[Page(_s.AcceptedPage)]));
        Assert.All(dest.Values, t => Assert.False(LibraryLinks.OpensApp(t)));
        Assert.All((await _s.ContentsAsync(LibraryScene.Surgery)).Items.SelectMany(i => i.EditActions),
            a => Assert.False(a.Target is OfficeAppTarget { FileId: var id } && id == _s.AcceptedFile));
    }

    [Fact]
    public async Task OverwritingTheWordFileInPlace_KeepsTheCatalogId_SoTheSopStaysRetired()
    {
        // Someone saves new contents over the retired SOP's Word file: same path, same catalog row.
        await _s.WriteAsync("Surgery/Sterilization.docx", SopBinder.Docx("Rewritten sterilization steps"));
        File.SetLastWriteTimeUtc(WordPath, DateTime.UtcNow.AddMinutes(5));
        await _s.B.SyncAsync();
        Assert.Equal(_s.AcceptedFile, (await _s.B.CatalogFileAsync("Surgery/Sterilization.docx")).Id);

        // Browsing, search and lists still leave it out.
        var surgery = await _s.ContentsAsync(LibraryScene.Surgery);
        Assert.DoesNotContain(surgery.Items, i => i.Ref == new ItemRef(ItemOrigin.SyncedFile, _s.AcceptedFile));
        Assert.Contains((SearchDb.ModuleSop, _s.AcceptedFile), await _s.B.HitLinks.HiddenAsync());
        Assert.Empty(await _lists.GetItemsAsync(UserListService.FavoritesKey));

        // The viewer, download and preview addresses still say retired (the API answers 410).
        Assert.True(await _s.B.RetiredCheck.IsRetiredFileAsync(LibraryArea.Sops, _s.AcceptedFile));
        Assert.True(await _s.B.RetiredCheck.IsRetiredPageAsync(LibraryArea.Sops, _s.AcceptedPage));
    }

    [Fact]
    public async Task ADifferentWordFileLaterPutAtTheSamePath_OpensNormally()
    {
        // The retired file goes, then a new Word file arrives at the same path: a new catalog ID.
        File.Delete(WordPath);
        await _s.B.SyncAsync();
        await _s.WriteAsync("Surgery/Sterilization.docx", SopBinder.Docx("New sterilization steps"));
        await _s.B.SyncAsync();
        var fresh = (await _s.B.CatalogFileAsync("Surgery/Sterilization.docx")).Id;
        Assert.NotEqual(_s.AcceptedFile, fresh);

        var row = (await _s.ContentsAsync(LibraryScene.Surgery)).Items.Single(i => i.Ref == new ItemRef(ItemOrigin.SyncedFile, fresh));
        Assert.Equal((LibraryItemType.WordFile, ItemActionKind.EditInWord), (row.Type, Assert.Single(row.EditActions).Kind));
        Assert.StartsWith("ms-word:", _s.B.Links.Href(row.EditActions[0].Target));
        Assert.Equal($"/sops/{fresh}", _s.B.Links.Href(row.Destination));
        Assert.False(await _s.B.RetiredCheck.IsRetiredFileAsync(LibraryArea.Sops, fresh));
        var hidden = await _s.B.HitLinks.HiddenAsync();
        Assert.DoesNotContain((SearchDb.ModuleSop, fresh), hidden);           // search shows the new file
        Assert.Contains((SearchDb.ModuleSop, _s.AcceptedFile), hidden);

        // An old bookmark to the retired file's ID still says retired.
        Assert.True(await _s.B.RetiredCheck.IsRetiredFileAsync(LibraryArea.Sops, _s.AcceptedFile));
    }
}
