using Library.Application.Abstractions;
using Library.Application.Queries.GetItemDestinations;
using Library.Application.Queries.GetRetiredItems;
using Library.Application.Queries.GetSectionContents;
using Library.Application.Queries.GetSectionTree;
using Library.Domain;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>The Library's query handlers on fakes only (no EF Core, SQLite or Blazor): the boundary test.</summary>
public sealed class LibraryHandlerTests
{
    private readonly FakeLibraryWorld _w = new();
    private static readonly SectionPath Forms = SectionPath.Of("Surgery", "Forms");

    private void AddFiles(int count, SectionPath section, int firstId = 100)
    {
        for (var i = 0; i < count; i++)
            _w.Files.Add((LibraryArea.Sops, new CatalogFile(firstId + i, $"Form {i}", $"Form {i}.pdf", $"x/Form {i}.pdf", section)));
    }

    [Fact]
    public async Task SectionContentsTakeAFixedNumberOfReads_HoweverManyRowsThereAre()
    {
        var handler = new GetSectionContentsQueryHandler(_w, _w, _w);
        AddFiles(3, Forms);
        _w.Pages.Add(new BinderPageRow(1, "Consent", LibraryArea.Sops, Forms));
        await handler.HandleAsync(new GetSectionContentsQuery(new SectionKey(LibraryArea.Sops, Forms)));
        var fewRows = _w.Reads;

        AddFiles(300, Forms, firstId: 1000);
        for (var i = 2; i < 200; i++) _w.Pages.Add(new BinderPageRow(i, $"Page {i}", LibraryArea.Sops, Forms));
        var before = _w.Reads;
        var contents = await handler.HandleAsync(new GetSectionContentsQuery(new SectionKey(LibraryArea.Sops, Forms)));

        Assert.Equal(4, fewRows);                  // files, pages, page SOPs, file SOPs
        Assert.Equal(fewRows, _w.Reads - before);
        Assert.Equal(502, contents.Items.Count());
    }

    [Fact]
    public async Task SectionContentsApplyTheStoredSopState()
    {
        _w.Pages.Add(new BinderPageRow(1, "Sterilization", LibraryArea.Sops, Forms));
        _w.Pages.Add(new BinderPageRow(2, "Hand hygiene", LibraryArea.Sops, Forms));
        _w.Files.Add((LibraryArea.Sops, new CatalogFile(40, "Sterilization", "Sterilization.docx", "Surgery/Forms/Sterilization.docx", Forms)));
        _w.Files.Add((LibraryArea.Sops, new CatalogFile(41, "Hand hygiene", "Hand hygiene.docx", "Surgery/Forms/Hand hygiene.docx", Forms)));
        _w.PageSops[1] = new PageSop(SopStanding.Official, 40);
        _w.FileSops[40] = new SourceSop(SopStanding.Official, 1);
        _w.PageSops[2] = new PageSop(SopStanding.Imported, 41);
        _w.FileSops[41] = new SourceSop(SopStanding.Imported, 2);

        var contents = await new GetSectionContentsQueryHandler(_w, _w, _w)
            .HandleAsync(new GetSectionContentsQuery(new SectionKey(LibraryArea.Sops, Forms)));

        Assert.Equal(
            [(new ItemRef(ItemOrigin.SyncedFile, 41), LibraryItemType.SopAwaitingReview), (new ItemRef(ItemOrigin.BinderPage, 1), LibraryItemType.OfficialSop)],
            contents.Items.Select(i => (i.Ref, i.Type)));
    }

    [Fact]
    public async Task DocsHaveNoSopRecords_SoTheirStateIsNotAsked()
    {
        _w.Pages.Add(new BinderPageRow(1, "Rota", LibraryArea.Docs, Forms));
        var contents = await new GetSectionContentsQueryHandler(_w, _w, _w)
            .HandleAsync(new GetSectionContentsQuery(new SectionKey(LibraryArea.Docs, Forms)));

        Assert.Equal(2, _w.Reads);
        Assert.Equal(LibraryItemType.DocPage, Assert.Single(contents.Items).Type);
    }

    [Fact]
    public async Task TheTreeMergesBothSourcesInTwoReads()
    {
        _w.Folders.Add((LibraryArea.Sops, new SectionFolder(Forms, 5)));
        _w.Sections.Add((LibraryArea.Sops, SectionPath.Of("surgery", "FORMS")));
        _w.Sections.Add((LibraryArea.Sops, SectionPath.Of("Front desk", "Forms")));
        _w.Sections.Add((LibraryArea.Docs, SectionPath.Of("Docs only")));

        var tree = await new GetSectionTreeQueryHandler(_w, _w).HandleAsync(new GetSectionTreeQuery(LibraryArea.Sops));

        Assert.Equal(2, _w.Reads);
        Assert.Equal(["Front desk", "Front desk / Forms", "Surgery", "Surgery / Forms"], tree.All.Select(n => n.Path.ToString()).Order());
        Assert.Equal(5, tree.Find(Forms)!.CatalogFolderId);
    }

    [Fact]
    public async Task DestinationsAreAskedInOneBatchPerKind_AndFollowTheRules()
    {
        _w.FileSops[40] = new SourceSop(SopStanding.Official, 1);
        _w.PageSops[2] = new PageSop(SopStanding.Flagged, 41);
        ItemLocator Sop(ItemOrigin o, int id) => new(LibraryArea.Sops, new ItemRef(o, id));
        var items = new[]
        {
            Sop(ItemOrigin.SyncedFile, 40), Sop(ItemOrigin.SyncedFile, 42),
            Sop(ItemOrigin.BinderPage, 2), Sop(ItemOrigin.BinderPage, 3),
            new ItemLocator(LibraryArea.Docs, new ItemRef(ItemOrigin.SyncedFile, 40)),
        };

        var found = await new GetItemDestinationsQueryHandler(_w).HandleAsync(new GetItemDestinationsQuery(items));

        Assert.Equal(2, _w.Reads);
        Assert.Equal(new PageTarget(LibraryArea.Sops, 1), found[items[0]]);
        Assert.Equal(new FileTarget(LibraryArea.Sops, 42), found[items[1]]);
        Assert.Equal(new FileTarget(LibraryArea.Sops, 41), found[items[2]]);
        Assert.Equal(new PageTarget(LibraryArea.Sops, 3), found[items[3]]);
        Assert.Equal(new FileTarget(LibraryArea.Docs, 40), found[items[4]]);
    }

    [Fact]
    public async Task RetiredItems_AreTheRetiredPagesAndTheirWordFiles_UnlessAFileWasImportedAgain()
    {
        _w.Retired.Add(new RetiredSop(PageId: 7, SourceFileId: 40));
        _w.Retired.Add(new RetiredSop(PageId: 8, SourceFileId: 41));   // its file was imported again since
        _w.Retired.Add(new RetiredSop(PageId: 9, SourceFileId: null));  // a retired Binder-only SOP
        _w.FileSops[40] = new SourceSop(SopStanding.Retired, 7);
        _w.FileSops[41] = new SourceSop(SopStanding.Imported, 12);

        var retired = await new GetRetiredItemsQueryHandler(_w).HandleAsync(new GetRetiredItemsQuery());

        ItemLocator P(int id) => new(LibraryArea.Sops, new ItemRef(ItemOrigin.BinderPage, id));
        ItemLocator F(int id) => new(LibraryArea.Sops, new ItemRef(ItemOrigin.SyncedFile, id));
        Assert.Equal([P(7), P(8), P(9), F(40)], retired.OrderBy(l => l.Ref.Origin).ThenBy(l => l.Ref.Id));
        Assert.Equal(2, _w.Reads);   // the retired records, then one batch for their files

        // The same rule the destinations query uses.
        var dest = await new GetItemDestinationsQueryHandler(_w).HandleAsync(new GetItemDestinationsQuery([F(40), F(41)]));
        Assert.IsType<RetiredSopTarget>(dest[F(40)]);
        Assert.IsType<FileTarget>(dest[F(41)]);
    }

    [Fact]
    public async Task TheSectionQueryCarriesTheSectionsOwnSyncedFolder_ForUpload()
    {
        _w.Folders.Add((LibraryArea.Sops, new SectionFolder(Forms, 12)));
        var withFolder = await new GetSectionContentsQueryHandler(_w, _w, _w).HandleAsync(new GetSectionContentsQuery(new SectionKey(LibraryArea.Sops, Forms)));
        var binderOnly = await new GetSectionContentsQueryHandler(_w, _w, _w).HandleAsync(
            new GetSectionContentsQuery(new SectionKey(LibraryArea.Sops, SectionPath.Of("Policies"))));

        Assert.Equal(12, withFolder.UploadFolderId);
        Assert.False(binderOnly.CanUpload);
    }
}

/// <summary>Clean Architecture: the Library's inner layers depend on nothing outside them.</summary>
public sealed class LibraryLayerTests
{
    private static string[] References(Type t) => t.Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();

    [Fact]
    public void TheDomainReferencesNoFrameworkDatabaseOrUi()
    {
        var refs = References(typeof(SectionPath));
        Assert.All(refs, r => Assert.True(r is "System.Runtime" or "System.Collections" or "System.Linq" || r.StartsWith("System."), r));
        Assert.DoesNotContain(refs, r => r.StartsWith("Microsoft.") || r.StartsWith("Sop.") || r.StartsWith("DecoSOP"));
    }

    [Fact]
    public void TheApplicationReferencesOnlyTheDomainAndTheSharedKernel()
    {
        var refs = References(typeof(GetSectionContentsQueryHandler));
        Assert.Contains("Library.Domain", refs);
        Assert.DoesNotContain(refs, r => r.StartsWith("Microsoft.") || r.StartsWith("Sop.") || r.StartsWith("DecoSOP"));
        Assert.All(refs, r => Assert.True(r.StartsWith("System.") || r is "Library.Domain" or "Core.Application", r));
    }
}
