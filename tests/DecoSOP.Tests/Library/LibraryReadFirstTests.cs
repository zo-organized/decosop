using DecoSOP.Components.Library;
using DecoSOP.Data;
using DecoSOP.Tests.Sop;
using DecoSOP.Models;
using DecoSOP.Services.Library;
using DecoSOP.Services.Search;
using Library.Application.Abstractions;
using Library.Application.Commands.PreparePreview;
using Library.Application.Queries.GetFileReading;
using Library.Domain;
using Sop.Application.Commands.ImportWordSop;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>
/// Read first (spec §7.2): selecting an item from any way in opens it to read in the third column
/// (an Official SOP as its HTML page, a file as its preview); only an explicit edit action in that
/// reading pane starts the Binder editor or a desktop app; and when there is no preview the pane
/// says why, without launching or downloading anything.
/// </summary>
public sealed class LibraryReadFirstTests : IAsyncLifetime
{
    private const string Origin = "http://decolibrary";
    private static readonly string[] AppOrDownload = ["ms-word:", "ms-excel:", "ms-powerpoint:", "/download"];

    private LibraryScene _s = null!;
    private readonly FakePreviews _previews = new();

    public async Task InitializeAsync() => _s = await LibraryScene.CreateAsync();
    public Task DisposeAsync() { _s.Dispose(); return Task.CompletedTask; }

    private static void AssertReadLink(string href)
        => Assert.DoesNotContain(AppOrDownload, bad => href.Contains(bad, StringComparison.OrdinalIgnoreCase));

    // ---- the domain rules ----

    public static TheoryData<SopStanding, string> EveryStateAndKind()
    {
        var data = new TheoryData<SopStanding, string>();
        foreach (var standing in Enum.GetValues<SopStanding>())
            foreach (var name in new[] { "SOP.docx", "Log.xlsx", "Deck.pptx", "Scan.pdf", "Chart.png", "Backup.zip" })
                data.Add(standing, name);
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryStateAndKind))]
    public void EveryDestinationOpensToRead_AndEveryEditIsAnExplicitAction(SopStanding standing, string fileName)
    {
        var file = new SyncedFile(40, "X", fileName, $"Surgery/{fileName}", LibraryArea.Sops, LibraryScene.Surgery, standing,
            standing == SopStanding.None ? null : 7);
        var page = new BinderPage(7, "X", LibraryArea.Sops, LibraryScene.Surgery, standing, standing == SopStanding.None ? null : 40);

        Assert.True(LibraryItemRules.IsReadOnly(LibraryItemRules.DestinationOf(file)));
        Assert.True(LibraryItemRules.IsReadOnly(LibraryItemRules.DestinationOf(page)));
        foreach (var item in new[] { LibraryItemRules.Browse(file), LibraryItemRules.Browse(page) }.OfType<LibraryItem>())
            Assert.All(item.EditActions, a => Assert.False(LibraryItemRules.IsReadOnly(a.Target)));
    }

    [Theory]
    [InlineData(FileKind.Pdf, true, false, PreviewKind.Original, null)]
    [InlineData(FileKind.Image, true, false, PreviewKind.Original, null)]
    [InlineData(FileKind.Word, true, true, PreviewKind.ConvertedPdf, null)]
    [InlineData(FileKind.Workbook, true, true, PreviewKind.ConvertedPdf, null)]
    [InlineData(FileKind.Presentation, true, true, PreviewKind.ConvertedPdf, null)]
    [InlineData(FileKind.Word, true, false, null, PreviewProblem.ConverterMissing)]
    [InlineData(FileKind.Workbook, true, false, null, PreviewProblem.ConverterMissing)]
    [InlineData(FileKind.Word, false, true, null, PreviewProblem.SourceMissing)]
    [InlineData(FileKind.Pdf, false, true, null, PreviewProblem.SourceMissing)]
    [InlineData(FileKind.Other, true, true, null, PreviewProblem.NotPreviewable)]
    public void ThePreviewPlan_NamesExactlyOneOutcome(FileKind kind, bool sourceExists, bool converter, PreviewKind? shows, PreviewProblem? problem)
    {
        var plan = FilePreviews.Plan(kind, sourceExists, converter);
        Assert.Equal((shows, problem), (plan.Kind, plan.Problem));
        Assert.Equal(problem is null, plan.IsAvailable);
    }

    [Fact]
    public void AConversionThatProducesNothing_IsAnUnreadableFile()
    {
        Assert.Equal(PreviewKind.ConvertedPdf, FilePreviews.AfterConversion(true).Kind);
        Assert.Equal(PreviewProblem.Unreadable, FilePreviews.AfterConversion(false).Problem);
    }

    // ---- every way in opens to read ----

    [Fact]
    public async Task NoMiddleColumnRow_LinksToAnAppOrADownload_AndTheRowHasNoButtons()
    {
        var selection = new LibrarySelection();
        var contents = new SectionContentsViewModel(_s.B.SectionContents, selection, _s.B.Links);
        foreach (var section in new[] { LibraryScene.Surgery, LibraryScene.SurgeryForms, LibraryScene.FrontDeskForms })
        {
            selection.Follow(Origin + LibraryLinks.SectionHref(new SectionKey(LibraryArea.Sops, section)));
            await contents.LoadAsync();
            var rows = contents.Groups.SelectMany(g => g.Items).ToList();
            Assert.NotEmpty(rows);
            Assert.All(rows, r => AssertReadLink(r.Href));
        }

        // A row has one link: no property of it is another button.
        Assert.DoesNotContain(typeof(SectionItemRow).GetProperties(), p => p.Name is "Primary" or "Actions" or "EditActions");
    }

    [Fact]
    public async Task SearchFavoritesListsAndBookmarks_OpenToRead_AtTheSameDestinationsAsBrowsing()
    {
        var hits = new[]
        {
            new SearchHit(SearchDb.ModuleSop, _s.AcceptedFile, "", "", "", "", "", 0),
            new SearchHit(SearchDb.ModuleOnlineSop, _s.AcceptedPage, "", "", "", "", "", 0),
            new SearchHit(SearchDb.ModuleOnlineSop, _s.WaitingPage, "", "", "", "", "", 0),
            new SearchHit(SearchDb.ModuleSop, _s.WaitingFile, "", "", "", "", "", 0),
            new SearchHit(SearchDb.ModuleSop, _s.Workbook, "", "", "", "", "", 0),
            new SearchHit(SearchDb.ModuleSop, _s.FrontDeskPdf, "", "", "", "", "", 0),
        };
        var search = await _s.B.HitLinks.ForAsync(hits);
        Assert.All(search.Values, AssertReadLink);

        var lists = _s.B.Lists(_s.B.Identity());
        await lists.GetListsAsync();     // the sidebar shows the lists first, which makes To Review
        foreach (var key in new[] { DecoSOP.Services.Users.UserListService.FavoritesKey, DecoSOP.Services.Users.UserListService.ReviewKey })
        {
            await lists.ToggleAsync(key, ListEntity.SopFile, _s.WaitingFile);
            await lists.ToggleAsync(key, ListEntity.SopFile, _s.Workbook);
            await lists.ToggleAsync(key, ListEntity.SopFile, _s.FrontDeskPdf);
            await lists.ToggleAsync(key, ListEntity.OnlinePage, _s.AcceptedPage);
            var entries = await lists.GetItemsAsync(key);
            Assert.Equal(4, entries.Count);
            Assert.All(entries, e => AssertReadLink(e.Href));
            Assert.Contains(entries, e => e.Href == $"/sops/{_s.WaitingFile}");          // the Word original, read
            Assert.Contains(entries, e => e.Href == $"/online/sops/page/{_s.AcceptedPage}"); // the HTML page, read
        }

        // A waiting-for-review SOP's working copy is never what staff read, from any way in.
        Assert.Equal($"/sops/{_s.WaitingFile}", search[(SearchDb.ModuleOnlineSop, _s.WaitingPage)]);
    }

    // ---- the reading pane ----

    private GetFileReadingQueryHandler Reading => new(_s.B.LibraryCatalog, _s.B.Standings, _previews);

    private FileReadingViewModel Pane()
        => new(Reading, new PreparePreviewCommandHandler(_s.B.LibraryCatalog, _previews), _s.B.Links);

    [Fact]
    public async Task AWaitingForReviewSop_PreviewsItsWordOriginal_AndOffersEditInWordOnly()
    {
        var pane = Pane();
        await pane.LoadAsync(LibraryArea.Sops, _s.WaitingFile);

        Assert.Equal(LibraryItemType.SopAwaitingReview, pane.Reading!.Item.Type);
        var edit = Assert.Single(pane.EditActions);
        Assert.Equal("Edit in Word", edit.Label);
        Assert.StartsWith("ms-word:ofe|u|file:///", edit.Href);

        // Opening it made no preview and launched nothing: the PDF is made only when asked.
        Assert.True(pane.IsPreparing);
        Assert.Equal(0, _previews.Conversions);
        await pane.PrepareAsync();
        Assert.Equal(1, _previews.Conversions);
        Assert.Equal($"/api/sops/{_s.WaitingFile}/preview-pdf", pane.PreviewSrc);
        Assert.Null(pane.Notice);
    }

    // ---- the re-review note beside Edit in Word ----

    [Fact]
    public async Task TheReReviewNote_ShowsForAWaitingWordSop_NotForAnOrdinaryWordForm_OrAnOfficialHtmlSop()
    {
        // A Word SOP waiting for review: the note, once, beside Edit in Word.
        var waiting = Pane();
        await waiting.LoadAsync(LibraryArea.Sops, _s.WaitingFile);
        Assert.Equal(["Edit in Word"], waiting.EditActions.Select(a => a.Label));
        Assert.Equal("If you change and save the Word file, the Binder copy must be checked against the updated file before it can go live.",
            waiting.ReReviewNote);

        // Not repeated in the no-preview notice, which offers Edit in Word too.
        _previews.Converter = false;
        var noPreview = Pane();
        await noPreview.LoadAsync(LibraryArea.Sops, _s.WaitingFile);
        await noPreview.PrepareAsync();
        Assert.Equal("Edit in Word", noPreview.Notice!.MainChoice!.Label);
        Assert.DoesNotContain("Binder copy", noPreview.Notice.Text);
        Assert.NotNull(noPreview.ReReviewNote);
        _previews.Converter = true;

        // An ordinary Word form: Edit in Word, no note.
        await _s.WriteAsync("Surgery/Forms/Visit form.docx", SopBinder.Docx("Visit"));
        await _s.B.SyncAsync();
        var form = Pane();
        await form.LoadAsync(LibraryArea.Sops, (await _s.B.CatalogFileAsync("Surgery/Forms/Visit form.docx")).Id);
        Assert.Equal(LibraryItemType.WordFile, form.Reading!.Item.Type);
        Assert.Equal(["Edit in Word"], form.EditActions.Select(a => a.Label));
        Assert.Null(form.ReReviewNote);

        // An Official SOP opens as its HTML page with Edit page, and its Word original has no pane: no note anywhere.
        var official = (await _s.ContentsAsync(LibraryScene.Surgery)).Items.Single(i => i.Type == LibraryItemType.OfficialSop);
        Assert.Equal([ItemActionKind.EditPage], official.EditActions.Select(a => a.Kind));
        Assert.False(LibraryItemRules.NeedsReReviewNote(official));
        Assert.Null(await Reading.HandleAsync(new GetFileReadingQuery(LibraryArea.Sops, _s.AcceptedFile)));
    }

    [Fact]
    public async Task AWorkbookPreviews_WithEditInExcel_AndAPdfPreviewsItself_WithNoEdit()
    {
        var workbook = Pane();
        await workbook.LoadAsync(LibraryArea.Sops, _s.Workbook);
        await workbook.PrepareAsync();
        Assert.Equal(["Edit in Excel"], workbook.EditActions.Select(a => a.Label));
        Assert.StartsWith("ms-excel:", workbook.EditActions[0].Href);
        Assert.Equal($"/api/sops/{_s.Workbook}/preview-pdf", workbook.PreviewSrc);

        var pdf = Pane();
        await pdf.LoadAsync(LibraryArea.Sops, _s.FrontDeskPdf);
        Assert.False(pdf.IsPreparing);
        Assert.Empty(pdf.EditActions);
        Assert.Equal($"/api/sops/{_s.FrontDeskPdf}/preview", pdf.PreviewSrc);
        Assert.False(pdf.ShowsImage);
        Assert.Equal(1, _previews.Conversions);         // only the workbook needed converting
    }

    [Fact]
    public async Task AnOfficialSopsWordOriginal_HasNoReadingPaneOfItsOwn()
        => Assert.Null(await Reading.HandleAsync(new GetFileReadingQuery(LibraryArea.Sops, _s.AcceptedFile)));

    [Fact]
    public async Task NoConverter_SaysSo_AndPutsEditInWordFirst_NotDownload()
    {
        _previews.Converter = false;
        var pane = Pane();
        await pane.LoadAsync(LibraryArea.Sops, _s.WaitingFile);
        await pane.PrepareAsync();

        Assert.Null(pane.PreviewSrc);
        var notice = pane.Notice!;
        Assert.Equal(PreviewProblem.ConverterMissing, notice.Problem);
        Assert.Contains("LibreOffice", notice.Text);
        Assert.Equal("Edit in Word", notice.MainChoice!.Label);
        Assert.StartsWith("ms-word:", notice.MainChoice.Href);
        Assert.True(notice.OffersDownload);
        Assert.Equal(0, _previews.Conversions);
    }

    [Fact]
    public async Task AFileTheConverterCantRead_IsUnreadable_WithEditInExcelFirst()
    {
        _previews.ConversionWorks = false;
        var pane = Pane();
        await pane.LoadAsync(LibraryArea.Sops, _s.Workbook);
        await pane.PrepareAsync();

        Assert.Equal(PreviewProblem.Unreadable, pane.Notice!.Problem);
        Assert.Contains("couldn't read", pane.Notice.Text);
        Assert.Equal("Edit in Excel", pane.Notice.MainChoice!.Label);
        Assert.Null(pane.PreviewSrc);
    }

    [Fact]
    public async Task AFileMissingFromTheServer_SaysSo_AndOffersNeitherAppNorDownload()
    {
        _previews.Missing.Add("Surgery/Hand hygiene.docx");
        var pane = Pane();
        await pane.LoadAsync(LibraryArea.Sops, _s.WaitingFile);
        await pane.PrepareAsync();

        Assert.False(pane.IsPreparing);
        Assert.Equal(PreviewProblem.SourceMissing, pane.Notice!.Problem);
        Assert.Contains("isn't in the synced folder", pane.Notice.Text);
        Assert.Null(pane.Notice.MainChoice);
        Assert.False(pane.Notice.OffersDownload);
        Assert.Equal(0, _previews.Conversions);
        Assert.Equal(["Edit in Word"], pane.EditActions.Select(a => a.Label));   // still an explicit choice in the toolbar
    }

    [Fact]
    public void AFileTheLibraryNeverPreviews_OffersADownload_AndNoApp()
    {
        var notice = FileReadingViewModel.NoticeFor(PreviewProblem.NotPreviewable, FileKind.Other, null);
        Assert.Null(notice.MainChoice);
        Assert.True(notice.OffersDownload);
    }

    // ---- the same SOP before and after acceptance ----

    [Fact]
    public async Task TheSameSop_ReadsAsItsWordPreviewBeforeAcceptance_AndAsItsHtmlPageAfter()
    {
        var docx = SopBinder.Docx("Induction steps");
        await _s.WriteAsync("Surgery/Induction.docx", docx);
        await _s.B.SyncAsync();
        var fileId = (await _s.B.CatalogFileAsync("Surgery/Induction.docx")).Id;
        var import = await _s.B.Import.HandleAsync(new ImportWordSopCommand(_s.SurgerySection, "Induction", "<p>Induction</p>",
            DateTime.UtcNow, "Surgery/Induction.docx", fileId, SourceHash.Of(docx), docx.Length, DateTime.UtcNow));
        var pageId = import.Page!.PageId;

        async Task<LibraryItem> RowAsync()
            => (await _s.ContentsAsync(LibraryScene.Surgery)).Items.Single(i => i.Title == "Induction");

        // Before: the Word original, previewed; Edit in Word. The unreviewed HTML is never the destination.
        var before = await RowAsync();
        Assert.Equal(LibraryItemType.SopAwaitingReview, before.Type);
        Assert.Equal($"/sops/{fileId}", _s.B.Links.Href(before.Destination));
        Assert.Equal([ItemActionKind.EditInWord], before.EditActions.Select(a => a.Kind));
        var pane = Pane();
        await pane.LoadAsync(LibraryArea.Sops, fileId);
        Assert.Equal(["Edit in Word"], pane.EditActions.Select(a => a.Label));

        var reviewed = await _s.B.ReviewAsync(import.SopId!.Value);
        Assert.True(reviewed.Succeeded, reviewed.Message);
        var published = await _s.B.GoLiveAsync(import.SopId!.Value);
        Assert.True(published.Succeeded, published.Message);

        // After: the HTML page; Edit page. The Word original has no reading pane of its own any more.
        var after = await RowAsync();
        Assert.Equal(LibraryItemType.OfficialSop, after.Type);
        Assert.Equal($"/online/sops/page/{pageId}", _s.B.Links.Href(after.Destination));
        Assert.Equal([ItemActionKind.EditPage], after.EditActions.Select(a => a.Kind));
        Assert.Equal($"/online/sops/page/{pageId}/edit", _s.B.Links.Href(after.EditActions[0].Target));
        Assert.Null(await Reading.HandleAsync(new GetFileReadingQuery(LibraryArea.Sops, fileId)));
    }

    /// <summary>The server's preview abilities, set by each test; counts conversions.</summary>
    private sealed class FakePreviews : IFilePreviews
    {
        public HashSet<string> Missing { get; } = [];
        public bool Converter { get; set; } = true;
        public bool ConversionWorks { get; set; } = true;
        public int Conversions { get; private set; }

        public Task<bool> SourceExistsAsync(LibraryArea area, string relativePath, CancellationToken ct = default)
            => Task.FromResult(!Missing.Contains(relativePath));

        public bool ConverterAvailable => Converter;

        public Task<bool> ConvertAsync(LibraryArea area, CatalogFile file, CancellationToken ct = default)
        {
            Conversions++;
            return Task.FromResult(ConversionWorks);
        }
    }
}
