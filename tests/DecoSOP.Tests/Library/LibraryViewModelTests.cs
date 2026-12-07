using DecoSOP.Components.Library;
using Library.Domain;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>The view models behind the three columns, on a real Library (no Blazor renderer).</summary>
public sealed class LibraryViewModelTests : IAsyncLifetime
{
    private const string Origin = "http://decolibrary";
    private LibraryScene _s = null!;
    private readonly LibrarySelection _selection = new();
    private readonly List<string> _history = [];

    public async Task InitializeAsync() => _s = await LibraryScene.CreateAsync();
    public Task DisposeAsync() { _s.Dispose(); return Task.CompletedTask; }

    private SectionTreeViewModel Tree() => new(_s.B.SectionTree, _selection, new NoLooks());
    private SectionContentsViewModel Contents() => new(_s.B.SectionContents, _selection, _s.B.Links);

    /// <summary>What MainLayout does on every navigation; the history list stands in for the browser's.</summary>
    private void Go(string href)
    {
        var uri = href.StartsWith("http") ? href : Origin + href;
        _history.Add(uri);
        _selection.Follow(uri);
    }

    private void Back()
    {
        _history.RemoveAt(_history.Count - 1);
        _selection.Follow(_history[^1]);
    }

    private sealed class NoLooks : IFolderLooks
    {
        public Task<IReadOnlyDictionary<int, FolderLook>> ForAreaAsync(LibraryArea area)
            => Task.FromResult<IReadOnlyDictionary<int, FolderLook>>(new Dictionary<int, FolderLook>());
    }

    [Fact]
    public async Task BrowseToAPage_ThenALinkedWorkbook_ThenBack_KeepsTheSameSection()
    {
        var tree = Tree();
        var contents = Contents();
        Go("/");
        await tree.LoadAsync();

        // Browse: choose Surgery in the tree.
        Go(tree.Rows.Single(r => r.Node.Path == LibraryScene.Surgery).Href);
        await contents.LoadAsync();
        var surgery = new SectionKey(LibraryArea.Sops, LibraryScene.Surgery);
        Assert.Equal(surgery, _selection.Section);

        // Open the accepted SOP's page from the middle column.
        var page = contents.Groups[0].Items.Single(i => i.Title == "Sterilization");
        Assert.StartsWith($"/online/sops/page/{_s.AcceptedPage}?in=", page.Href);
        Go(page.Href);
        Assert.Equal(surgery, _selection.Section);
        Assert.True(SectionContentsViewModel.IsOpen(page, _history[^1]));

        // The page links to a workbook in another section (a plain link in the page's HTML).
        Go($"/sops/{_s.Workbook}");
        Assert.Equal(surgery, _selection.Section);

        // Back returns to the page, and the section is still the one selected.
        Back();
        Assert.Equal(surgery, _selection.Section);
        await contents.LoadAsync();
        Assert.Equal(surgery, contents.Contents!.Key);
        Assert.True(SectionContentsViewModel.IsOpen(page, _history[^1]));
    }

    [Fact]
    public void TheSelectionFollowsTheUrl()
    {
        var forms = new SectionKey(LibraryArea.Sops, LibraryScene.SurgeryForms);
        Go(LibraryLinks.SectionHref(forms));
        Assert.Equal((LibraryArea.Sops, forms), (_selection.Area, _selection.Section));

        Go("/settings");                                   // neither area: nothing changes
        Assert.Equal(forms, _selection.Section);

        Go("/documents");                                  // an area's start page clears it
        Assert.Equal((LibraryArea.Docs, (SectionKey?)null), (_selection.Area, _selection.Section));

        Back();                                            // and Back brings it back
        Back();
        Assert.Equal(forms, _selection.Section);

        // A folder named with a slash survives the round trip; a malformed value is ignored.
        var odd = new SectionKey(LibraryArea.Docs, SectionPath.Of("HR", "A/B forms"));
        Assert.Equal(odd, LibraryLocation.SectionOf(Origin + LibraryLinks.SectionHref(odd)));
        Assert.Null(LibraryLocation.SectionOf(Origin + "/sops/section?in=nowhere%2FX"));
    }

    [Fact]
    public async Task TheMiddleColumnShowsTheSectionWithButtonsByType_AndSubsectionsCollapse()
    {
        var contents = Contents();
        Go(LibraryLinks.SectionHref(new SectionKey(LibraryArea.Sops, LibraryScene.Surgery)));
        await contents.LoadAsync();

        Assert.Equal("Surgery", contents.Title);
        Assert.Equal(["", "Forms"], contents.Groups.Select(g => g.Label));
        var rows = contents.Groups.SelectMany(g => g.Items).ToDictionary(i => i.Title);
        Assert.Equal(("Official SOP", "Edit page", false), (rows["Sterilization"].TypeLabel, rows["Sterilization"].Primary!.Label, rows["Sterilization"].Primary!.OpensApp));
        Assert.Equal(("Waiting for review", "Open original", true), (rows["Hand hygiene"].TypeLabel, rows["Hand hygiene"].Primary!.Label, rows["Hand hygiene"].Primary!.OpensApp));
        Assert.Equal(("Excel", "Open in Excel", true), (rows["Consent log"].TypeLabel, rows["Consent log"].Primary!.Label, rows["Consent log"].Primary!.OpensApp));
        Assert.StartsWith("ms-excel:", rows["Consent log"].Primary!.Href);   // app links carry no selection
        Assert.DoesNotContain(rows.Keys, t => t == "Sign-in sheet");

        contents.ToggleGroup(LibraryScene.SurgeryForms);
        Assert.True(contents.Groups.Single(g => g.Label == "Forms").Collapsed);
    }

    [Fact]
    public async Task TheTreeOpensTheWayToTheSelectedSection_AndMarksIt()
    {
        var tree = Tree();
        Go(LibraryLinks.SectionHref(new SectionKey(LibraryArea.Sops, LibraryScene.FrontDeskForms)));
        await tree.LoadAsync();

        Assert.Equal(["Front desk", "Forms", "Surgery"], tree.Rows.Select(r => r.Node.Name));
        Assert.Equal([false, true, false], tree.Rows.Select(r => r.Selected));
        Assert.Equal([0, 1, 0], tree.Rows.Select(r => r.Depth));

        tree.Toggle(LibraryScene.Surgery);
        Assert.Equal(["Front desk", "Forms", "Surgery", "Forms"], tree.Rows.Select(r => r.Node.Name));

        Go("/documents");                                  // the other area has its own tree
        await tree.LoadAsync();
        Assert.Equal(LibraryArea.Docs, tree.Tree!.Area);
        Assert.Empty(tree.Rows);
    }

    [Fact]
    public void TheSidebarSearchKeepsTheAreaAndFollowsTheResultsPage()
    {
        var sidebar = new SidebarViewModel(_selection);
        Go("/documents");
        sidebar.Query = " rota ";
        Assert.Equal("/search?q=rota&from=doc", sidebar.ResultsHref);

        sidebar.FollowLocation(Origin + "/search?q=hand%20wash&from=sop");
        Assert.Equal("hand wash", sidebar.Query);
        sidebar.FollowLocation(Origin + "/documents/3");
        Assert.Equal("", sidebar.Query);
        Assert.Equal(("/documents", "/online/documents/new", false), (sidebar.HomeHref, sidebar.NewPageHref, sidebar.ShowsReviewImports));
    }
}
