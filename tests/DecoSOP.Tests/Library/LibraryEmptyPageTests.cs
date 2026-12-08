using System.Text;
using DecoSOP.Components.Library;
using DecoSOP.Models;
using DecoSOP.Services.Online;
using Library.Application.Abstractions;
using Library.Application.Queries.GetSectionContents;
using Library.Domain;
using Microsoft.JSInterop;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>
/// A titled page with no body: it saves (the editor no longer crashes on an empty body), the
/// Library marks it "Empty", and it opens as "This page has no content yet." (the view asks
/// <see cref="PageBody.IsEmpty(string?)"/>).
/// </summary>
public sealed class LibraryEmptyPageTests
{
    // ---- The rule (domain) ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t")]
    [InlineData("<p></p>")]
    [InlineData("<p>&nbsp;</p>")]
    [InlineData("<p><br></p>\n<p>&#160;</p>")]
    [InlineData("<p><br data-mce-bogus=\"1\"></p>")]
    [InlineData("<div><span> </span></div>")]
    [InlineData("<p>\u200B</p>")]
    [InlineData("<!-- note --><p></p>")]
    [InlineData("<style>p { color: red }</style><p></p>")]
    public void NoVisibleTextAndNothingEmbedded_IsEmpty(string? html) => Assert.True(PageBody.IsEmpty(html));

    [Theory]
    [InlineData("<p>Wash hands.</p>")]
    [InlineData("<p>&nbsp;x</p>")]
    [InlineData("<p>&amp;</p>")]
    [InlineData("<p><img src=\"data:image/png;base64,AAAA\"></p>")]
    [InlineData("<table><tr><td></td></tr></table>")]
    [InlineData("<hr>")]
    public void TextOrSomethingEmbedded_IsContent(string html) => Assert.False(PageBody.IsEmpty(html));

    [Fact]
    public void ALongBodyIsNeverEmpty_SoListsNeedOnlyTheStartOfEachPage()
    {
        var blanks = string.Concat(Enumerable.Repeat("<p></p>", PageBody.ScanLimit / 7 + 1));
        Assert.True(blanks.Length > PageBody.ScanLimit);
        Assert.False(PageBody.IsEmpty(blanks));

        Assert.True(PageBody.IsEmpty(new PageBodySample("<p></p>", 7)));
        Assert.False(PageBody.IsEmpty(new PageBodySample("", PageBody.ScanLimit + 1)));   // not read: too long to be empty
        Assert.False(PageBody.IsEmpty(new PageBodySample("<p>Hi</p>", 9)));
    }

    // ---- Reading the editor (the save path), with a fake JS runtime ----

    [Fact]
    public async Task AnEmptyEditorIsNotAskedForAStream_ItReadsAsAnEmptyBody()
    {
        var js = new FakeJs(state: "empty", getContent: () => throw new InvalidOperationException("no stream for an empty editor"));
        var content = await new EditorContentReader(js).ReadAsync("online-editor", 1000);

        Assert.True(content.Succeeded);
        Assert.Equal("", content.Html);
        Assert.Equal([("onlineEditor.contentState", (object?)"online-editor")], js.Calls);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData(null)]
    [InlineData("something new")]
    public async Task AMissingEditor_IsNeverTakenForAnEmptyOne_NothingIsSaved(string? state)
    {
        // Not loaded yet, or its script failed: the page's text must not be replaced with "".
        var js = new FakeJs(state: state, getContent: () => throw new InvalidOperationException("never read a missing editor"));
        var content = await new EditorContentReader(js).ReadAsync("online-editor", 1000);

        Assert.False(content.Succeeded);
        Assert.Equal(EditorContentReader.EditorMissing, content.Error);
        Assert.Equal(["onlineEditor.contentState"], js.Calls.Select(c => c.Item1));
    }

    [Theory]
    [InlineData("empty", EditorContentState.Empty)]
    [InlineData("content", EditorContentState.Content)]
    [InlineData("missing", EditorContentState.Missing)]
    [InlineData("", EditorContentState.Missing)]
    [InlineData(null, EditorContentState.Missing)]
    public void OnlyEmptyAndContentAreTrusted(string? state, EditorContentState expected)
        => Assert.Equal(expected, EditorContentReader.ParseState(state));

    [Fact]
    public async Task AnEditorThatCantBeRead_GivesAMessage_NotACrash()
    {
        var js = new FakeJs(state: "content", getContent: () => throw new JSException("Length must be a positive value."));
        var content = await new EditorContentReader(js).ReadAsync("online-editor", 1000);

        Assert.False(content.Succeeded);
        Assert.StartsWith(EditorContentReader.ReadFailed, content.Error);
        Assert.Contains("Length must be a positive value.", content.Error);
    }

    [Fact]
    public async Task TheEditorsHtml_IsReadFromTheStream_AndTheStreamIsReleased()
    {
        var stream = new FakeStream("<p>Wash hands. Ça va.</p>");
        var js = new FakeJs(state: "content", getContent: () => stream);
        var content = await new EditorContentReader(js).ReadAsync("online-editor", 1000);

        Assert.True(content.Succeeded);
        Assert.Equal("<p>Wash hands. Ça va.</p>", content.Html);
        Assert.True(stream.Disposed);
        Assert.Equal(["onlineEditor.contentState", "onlineEditor.getContent"], js.Calls.Select(c => c.Item1));
    }

    [Fact]
    public async Task AnEditorThatCantSayWhatItHolds_GivesAMessageToo()
    {
        var js = new FakeJs(stateError: new JSException("tinymce is not defined"), getContent: () => null);
        var content = await new EditorContentReader(js).ReadAsync("online-editor", 1000);
        Assert.False(content.Succeeded);
        Assert.Contains("tinymce is not defined", content.Error);
    }

    // ---- Saving and showing it (real Binder and catalog, SQLite) ----

    [Fact]
    public async Task ANewTitledPageWithNoBody_SavesAndIsMarkedEmpty_InSopsAndDocs()
    {
        using var s = await LibraryScene.CreateAsync();
        var writer = s.B.Writer();

        var sop = await writer.CreateAsync(OnlineModule.Sop, s.SurgerySection, "Instrument tray (to write)", "");
        var handbook = await s.B.Binder.CreateSectionAsync(OnlineModule.Doc, "Handbook", null);
        var doc = await writer.CreateAsync(OnlineModule.Doc, handbook.Id, "Welcome", "");

        Assert.Equal("", (await s.B.PageAsync(sop.Id)).Html);
        var surgery = await s.ContentsAsync(LibraryScene.Surgery);
        var sopRow = surgery.Items.Single(i => i.Ref == new ItemRef(ItemOrigin.BinderPage, sop.Id));
        Assert.True(sopRow.IsEmpty);
        Assert.Equal(LibraryItemType.OfficialSop, sopRow.Type);
        Assert.False(surgery.Items.Single(i => i.Ref == new ItemRef(ItemOrigin.BinderPage, s.AcceptedPage)).IsEmpty);

        var docs = await s.ContentsAsync(SectionPath.Of("Handbook"), LibraryArea.Docs);
        Assert.True(docs.Items.Single(i => i.Ref == new ItemRef(ItemOrigin.BinderPage, doc.Id)).IsEmpty);
    }

    [Theory]
    [InlineData(OnlineModule.Sop)]
    [InlineData(OnlineModule.Doc)]
    public async Task EditingAPage_DeletingAllItsText_Saves_AndItBecomesEmpty_ThenNotWhenTextReturns(string module)
    {
        using var s = await LibraryScene.CreateAsync();
        var writer = s.B.Writer();
        var area = module == OnlineModule.Doc ? LibraryArea.Docs : LibraryArea.Sops;
        var section = await s.B.Binder.CreateSectionAsync(module, "Notes", null);
        var page = await writer.CreateAsync(module, section.Id, "Recall list", "<p>Call on Mondays.</p>");
        async Task<bool> EmptyAsync() => (await s.ContentsAsync(SectionPath.Of("Notes"), area)).Items
            .Single(i => i.Ref == new ItemRef(ItemOrigin.BinderPage, page.Id)).IsEmpty;
        Assert.False(await EmptyAsync());

        // TinyMCE leaves an empty paragraph when everything is deleted.
        var cleared = await writer.SaveAsync(page.Id, section.Id, "Recall list", "<p>&nbsp;</p>", page.Version, overwrite: false);
        Assert.Equal(OnlineSaveStatus.Saved, cleared.Status);
        Assert.True(await EmptyAsync());
        Assert.True(PageBody.IsEmpty((await s.B.PageAsync(page.Id)).Html));   // what the page view asks

        var current = await s.B.PageAsync(page.Id);
        var refilled = await writer.SaveAsync(page.Id, section.Id, "Recall list", "<p>Call on Tuesdays.</p>", current.Version, overwrite: false);
        Assert.Equal(OnlineSaveStatus.Saved, refilled.Status);
        Assert.False(await EmptyAsync());
    }

    // ---- Together with read first (PR 11) ----

    [Fact]
    public async Task AnEmptyPage_ShowsOnceMarkedEmptyWithNoButton_OpensToRead_OffersEditPage_AndAMissingEditorSavesNothing()
    {
        using var s = await LibraryScene.CreateAsync();
        var page = await s.B.Writer().CreateAsync(OnlineModule.Sop, s.SurgerySection, "Instrument tray (to write)", "");
        var before = await s.B.PageAsync(page.Id);

        // The middle column: the page once, marked "Empty", and a row has nothing but its read link.
        var selection = new LibrarySelection();
        selection.Follow("http://decolibrary" + LibraryLinks.SectionHref(new SectionKey(LibraryArea.Sops, LibraryScene.Surgery)));
        var column = new SectionContentsViewModel(s.B.SectionContents, selection, s.B.Links);
        await column.LoadAsync();
        var row = Assert.Single(column.Groups.SelectMany(g => g.Items), i => i.Title == "Instrument tray (to write)");
        Assert.Equal(SectionContentsViewModel.EmptyMarker, row.Marker);
        Assert.Equal(["Ref", "Title", "Type", "TypeLabel", "Href", "Marker"], typeof(SectionItemRow).GetProperties().Select(p => p.Name));

        // Selecting it opens the page to read; Edit page is the reading pane's explicit action.
        Assert.StartsWith($"/online/sops/page/{page.Id}", row.Href);
        Assert.DoesNotContain("/edit", row.Href);
        var item = (await s.ContentsAsync(LibraryScene.Surgery)).Items.Single(i => i.Ref == new ItemRef(ItemOrigin.BinderPage, page.Id));
        Assert.True(item.IsEmpty);
        Assert.True(LibraryItemRules.IsReadOnly(item.Destination));
        var edit = Assert.Single(item.EditActions);
        Assert.Equal(ItemActionKind.EditPage, edit.Kind);
        Assert.Equal($"/online/sops/page/{page.Id}/edit", s.B.Links.Href(edit.Target));

        // Save with the editor missing: the editor reads nothing, so it saves nothing (OnlinePageEditor
        // returns on a failed read before calling the writer) and the page is as it was.
        var js = new FakeJs(state: "missing", getContent: () => throw new InvalidOperationException("never read a missing editor"));
        var content = await new EditorContentReader(js).ReadAsync("online-editor", 1000);
        Assert.False(content.Succeeded);
        Assert.Equal(EditorContentReader.EditorMissing, content.Error);
        var after = await s.B.PageAsync(page.Id);
        Assert.Equal((before.Html, before.Version), (after.Html, after.Version));
    }

    // ---- The marker (view model, on fakes) ----

    [Fact]
    public async Task TheMiddleColumnMarksAnEmptyPage_AndNothingElse()
    {
        var w = new FakeLibraryWorld();
        var forms = SectionPath.Of("Surgery", "Forms");
        w.Sections.Add((LibraryArea.Docs, forms));
        w.Pages.Add(new BinderPageRow(1, "Placeholder", LibraryArea.Docs, forms, new PageBodySample("<p></p>", 7)));
        w.Pages.Add(new BinderPageRow(2, "Written", LibraryArea.Docs, forms, new PageBodySample("<p>Text</p>", 11)));
        w.Pages.Add(new BinderPageRow(3, "Long", LibraryArea.Docs, forms, new PageBodySample("", 90_000)));
        w.Pages.Add(new BinderPageRow(4, "Unknown", LibraryArea.Docs, forms));
        w.Files.Add((LibraryArea.Docs, new CatalogFile(10, "Leave form", "Leave form.pdf", "Surgery/Forms/Leave form.pdf", forms)));

        var selection = new LibrarySelection();
        selection.Follow("http://decolibrary" + LibraryLinks.SectionHref(new SectionKey(LibraryArea.Docs, forms)));
        var vm = new SectionContentsViewModel(new GetSectionContentsQueryHandler(w, w, w), selection,
            new LibraryLinks(new OfficeLinkSettings(null, "C:/sops", null, "C:/docs")));
        await vm.LoadAsync();

        var markers = vm.Groups.SelectMany(g => g.Items).ToDictionary(i => i.Title, i => i.Marker);
        Assert.Equal(SectionContentsViewModel.EmptyMarker, markers["Placeholder"]);
        Assert.Equal("Empty", SectionContentsViewModel.EmptyMarker);
        Assert.Null(markers["Written"]);
        Assert.Null(markers["Long"]);
        Assert.Null(markers["Unknown"]);
        Assert.Null(markers["Leave form"]);
    }

    // ---- Fakes ----

    /// <summary>The editor's two calls: contentState (or its failure) and getContent (the stream, or a failure).</summary>
    private sealed class FakeJs(Func<object?> getContent, string? state = "content", JSException? stateError = null) : IJSRuntime
    {
        public List<(string, object?)> Calls { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            Calls.Add((identifier, args?.FirstOrDefault()));
            return identifier switch
            {
                "onlineEditor.contentState" when stateError is not null => throw stateError,
                "onlineEditor.contentState" => ValueTask.FromResult((TValue)(object?)state!),
                "onlineEditor.getContent" => ValueTask.FromResult((TValue)getContent()!),
                _ => throw new InvalidOperationException($"Unexpected call {identifier}"),
            };
        }
    }

    private sealed class FakeStream(string html) : IJSStreamReference
    {
        private readonly byte[] _bytes = Encoding.UTF8.GetBytes(html);
        public bool Disposed { get; private set; }
        public long Length => _bytes.Length;

        public ValueTask<Stream> OpenReadStreamAsync(long maxAllowedSize = 512000, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<Stream>(new MemoryStream(_bytes));

        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }
}
