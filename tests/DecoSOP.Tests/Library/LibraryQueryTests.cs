using DecoSOP.Components.Library;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services.Library;
using DecoSOP.Services.Users;
using Library.Application.Queries.GetSectionContents;
using Library.Application.Queries.GetSectionTree;
using Library.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>The section query, the tree and item routing on a real catalog and Binder (SQLite).</summary>
public sealed class LibraryQueryTests : IAsyncLifetime
{
    private LibraryScene _s = null!;

    public async Task InitializeAsync() => _s = await LibraryScene.CreateAsync();
    public Task DisposeAsync() { _s.Dispose(); return Task.CompletedTask; }

    [Fact]
    public async Task TwoDepartmentsFormsFolders_KeepTheirOwnContents()
    {
        await _s.B.Binder.CreatePageAsync(OnlineModule.Doc, null, "Unrelated doc", "<p>x</p>");

        var surgery = await _s.ContentsAsync(LibraryScene.SurgeryForms);
        var frontDesk = await _s.ContentsAsync(LibraryScene.FrontDeskForms);

        Assert.Equal(["Consent log"], surgery.Items.Select(i => i.Title));
        Assert.Equal(["Sign-in sheet"], frontDesk.Items.Select(i => i.Title));

        var tree = await _s.B.SectionTree.HandleAsync(new GetSectionTreeQuery(LibraryArea.Sops));
        Assert.Equal(["Front desk", "Front desk / Forms", "Surgery", "Surgery / Forms"], tree.All.Select(n => n.Path.ToString()).Order());
        Assert.All(tree.All, n => Assert.NotNull(n.CatalogFolderId));   // Binder sections merged onto the synced folders
    }

    [Fact]
    public async Task AnAcceptedSopAppearsOnce_AndAnUnacceptedImportAsItsWordOriginal()
    {
        var surgery = await _s.ContentsAsync(LibraryScene.Surgery);

        var own = surgery.Groups.Single(g => g.Path == LibraryScene.Surgery).Items;
        Assert.Equal(
            [("Hand hygiene", LibraryItemType.SopAwaitingReview, new ItemRef(ItemOrigin.SyncedFile, _s.WaitingFile)),
             ("Sterilization", LibraryItemType.OfficialSop, new ItemRef(ItemOrigin.BinderPage, _s.AcceptedPage))],
            own.Select(i => (i.Title, i.Type, i.Ref)));
        Assert.Equal([LibraryScene.Surgery, LibraryScene.SurgeryForms], surgery.Groups.Select(g => g.Path));
        Assert.Equal(LibraryItemType.Workbook, Assert.Single(surgery.Groups[1].Items).Type);
    }

    [Fact]
    public async Task SelectingOpensToRead_AndTheEditActionsLinkWhereSpec72Says()
    {
        var items = (await _s.ContentsAsync(LibraryScene.Surgery)).Items.ToDictionary(i => i.Title);
        var links = _s.B.Links;
        string Edit(string title) => links.Href(Assert.Single(items[title].EditActions).Target);

        // An Official SOP opens as its HTML page; Edit page opens the Binder editor.
        Assert.Equal($"/online/sops/page/{_s.AcceptedPage}", links.Href(items["Sterilization"].Destination));
        Assert.Equal($"/online/sops/page/{_s.AcceptedPage}/edit", Edit("Sterilization"));
        // An SOP waiting for review opens its Word original's preview; Edit in Word opens Word.
        Assert.Equal($"/sops/{_s.WaitingFile}", links.Href(items["Hand hygiene"].Destination));
        Assert.StartsWith("ms-word:ofe|u|file:///", Edit("Hand hygiene"));
        Assert.EndsWith("Surgery/Hand%20hygiene.docx", Edit("Hand hygiene"));
        // A workbook opens its preview; Edit in Excel opens Excel.
        Assert.Equal($"/sops/{_s.Workbook}", links.Href(items["Consent log"].Destination));
        Assert.StartsWith("ms-excel:ofe|u|file:///", Edit("Consent log"));

        // A PDF opens its preview and has no edit action.
        var pdf = Assert.Single((await _s.ContentsAsync(LibraryScene.FrontDeskForms)).Items);
        Assert.Equal($"/sops/{_s.FrontDeskPdf}", links.Href(pdf.Destination));
        Assert.Empty(pdf.EditActions);

        Assert.All(items.Values, i => Assert.True(LibraryItemRules.IsReadOnly(i.Destination)));
    }

    [Fact]
    public async Task TheSectionQueryUsesAFixedNumberOfReads_NotOnePerRow()
    {
        async Task<(int Commands, int Batches, int Rows)> RunAsync()
        {
            var counter = new CommandCounter();
            var standings = new CountingStandings(_s.B.Standings);
            var handler = new GetSectionContentsQueryHandler(
                new CatalogLibrary(counter.Catalog(_s.B.CatalogPath)), new BinderLibrarySections(counter.Online(_s.B.OnlinePath)), standings);
            var contents = await handler.HandleAsync(new GetSectionContentsQuery(new SectionKey(LibraryArea.Sops, LibraryScene.Surgery)));
            return (counter.Commands, standings.Batches, contents.Items.Count());
        }

        var small = await RunAsync();
        for (var i = 0; i < 25; i++) await _s.WriteAsync($"Surgery/Forms/Form {i}.pdf", [(byte)i]);
        await _s.B.SyncAsync();
        for (var i = 0; i < 25; i++)
            await _s.B.ImportAsync($"Imported {i}", catalogId: null, sectionId: _s.SurgeryFormsSection);
        var large = await RunAsync();

        Assert.Equal(small.Rows + 25, large.Rows);   // the imports' working copies stay hidden
        Assert.Equal((4, 2), (small.Commands, small.Batches));
        Assert.Equal((small.Commands, small.Batches), (large.Commands, large.Batches));
    }

    private static DecoSOP.Services.Search.SearchHit Hit(string module, int id) => new(module, id, "", "", "", "", "", 0);

    [Fact]
    public async Task BrowsingSearchAndListsAgreeOnWhereEachItemOpens()
    {
        var browse = (await _s.ContentsAsync(LibraryScene.Surgery)).Items.ToDictionary(i => i.Ref, i => _s.B.Links.Href(i.Destination));

        // Search, for the same things (and for the hidden working copy and the accepted original).
        var hits = new[]
        {
            Hit(SearchDb.ModuleSop, _s.AcceptedFile),
            Hit(SearchDb.ModuleOnlineSop, _s.AcceptedPage),
            Hit(SearchDb.ModuleOnlineSop, _s.WaitingPage),
            Hit(SearchDb.ModuleSop, _s.WaitingFile),
            Hit(SearchDb.ModuleSop, _s.Workbook),
        };
        var search = await _s.B.HitLinks.ForAsync(hits);

        // A custom list holding the same five.
        var identity = _s.B.Identity();
        var lists = _s.B.Lists(identity);
        var key = await lists.CreateListAsync("Training");
        await lists.ToggleAsync(key, ListEntity.SopFile, _s.AcceptedFile);
        await lists.ToggleAsync(key, ListEntity.OnlinePage, _s.AcceptedPage);
        await lists.ToggleAsync(key, ListEntity.OnlinePage, _s.WaitingPage);
        await lists.ToggleAsync(key, ListEntity.SopFile, _s.WaitingFile);
        await lists.ToggleAsync(key, ListEntity.SopFile, _s.Workbook);
        var list = (await lists.GetItemsAsync(key)).ToDictionary(e => (e.EntityType, e.EntityId), e => e.Href);

        var page = $"/online/sops/page/{_s.AcceptedPage}";
        var original = $"/sops/{_s.WaitingFile}";
        var workbook = $"/sops/{_s.Workbook}";
        Assert.Equal(page, browse[new ItemRef(ItemOrigin.BinderPage, _s.AcceptedPage)]);
        Assert.Equal(original, browse[new ItemRef(ItemOrigin.SyncedFile, _s.WaitingFile)]);
        Assert.Equal(workbook, browse[new ItemRef(ItemOrigin.SyncedFile, _s.Workbook)]);

        Assert.Equal([page, page, original, original, workbook],
            hits.Select(h => search[(h.Module, h.FileId)]));
        Assert.Equal([page, page, original, original, workbook],
            new[]
            {
                list[(ListEntity.SopFile, _s.AcceptedFile)], list[(ListEntity.OnlinePage, _s.AcceptedPage)],
                list[(ListEntity.OnlinePage, _s.WaitingPage)], list[(ListEntity.SopFile, _s.WaitingFile)],
                list[(ListEntity.SopFile, _s.Workbook)],
            });
    }

    [Fact]
    public async Task ListsAreGroupedBySection_AndTwoFormsFoldersStayApart()
    {
        var identity = _s.B.Identity();
        var lists = _s.B.Lists(identity);
        await lists.GetListsAsync();
        await lists.ToggleAsync(UserListService.ReviewKey, ListEntity.SopFile, _s.Workbook);
        await lists.ToggleAsync(UserListService.ReviewKey, ListEntity.SopFile, _s.FrontDeskPdf);
        await lists.ToggleAsync(UserListService.ReviewKey, ListEntity.OnlinePage, _s.AcceptedPage);
        await using (var db = _s.B.CatalogDb.CreateDbContext())
        {
            var formsFolder = await db.SopCategories.SingleAsync(c => c.Name == "Forms" && c.Parent!.Name == "Surgery");
            await lists.ToggleAsync(UserListService.ReviewKey, ListEntity.SopCategory, formsFolder.Id);
        }

        var vm = new ListPanelViewModel(lists);
        await vm.LoadAsync(UserListService.ReviewKey);

        Assert.Equal(
            [("SOPs / Front desk / Forms", "Sign-in sheet"), ("SOPs / Surgery", "Forms"), ("SOPs / Surgery", "Sterilization"), ("SOPs / Surgery / Forms", "Consent log")],
            vm.Groups.SelectMany(g => g.Entries.Select(e => (g.Section, e.Title))).OrderBy(x => x.Section).ThenBy(x => x.Title));
        // A folder on a list selects its section.
        var folder = vm.Entries!.Single(e => e.Badge == "FOLDER");
        Assert.Equal(new SectionKey(LibraryArea.Sops, LibraryScene.SurgeryForms), LibraryLocation.SectionOf("http://x" + folder.Href));
    }
}
