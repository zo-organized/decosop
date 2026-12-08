using DecoSOP.Components.Library;
using DecoSOP.Models;
using DecoSOP.Services.Online;
using Library.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>
/// One section, three ways in: the tree, a start-page card and an old folder bookmark
/// (<c>/sops/category/{id}</c>, <c>/documents/category/{id}</c>). Each gives the same address,
/// the same contents and exactly one Upload action where uploads are supported (a synced folder),
/// and none where they are not. SOPs and Docs, on a real catalog and Binder (SQLite).
/// </summary>
public sealed class LibraryRouteTests : IAsyncLifetime
{
    private const string Origin = "http://decolibrary";
    private LibraryScene _s = null!;
    private readonly LibrarySelection _selection = new();

    private static readonly SectionPath Policies = SectionPath.Of("Policies");
    private static readonly SectionPath PolicyForms = SectionPath.Of("Policies", "Forms");
    private static readonly SectionPath Handbook = SectionPath.Of("Handbook");     // Docs: Binder only
    private static readonly SectionPath Training = SectionPath.Of("Training");     // SOPs: Binder only

    public async Task InitializeAsync()
    {
        _s = await LibraryScene.CreateAsync();

        // Docs: synced folders on disk, one Binder section beside them with the same name, one Binder-only section.
        await WriteDocAsync("Policies/Leave policy.pdf", [1, 2]);
        await WriteDocAsync("Policies/Forms/Leave request.docx", [3, 4]);
        await _s.B.SyncDocsAsync();
        var policies = (await _s.B.Binder.CreateSectionAsync(OnlineModule.Doc, "Policies", null)).Id;
        await _s.B.Binder.CreatePageAsync(OnlineModule.Doc, policies, "Remote work", "<p>Remote</p>", "Pat");
        var handbook = (await _s.B.Binder.CreateSectionAsync(OnlineModule.Doc, "Handbook", null)).Id;
        await _s.B.Binder.CreatePageAsync(OnlineModule.Doc, handbook, "Welcome", "<p>Hi</p>", "Pat");

        // SOPs: a Binder-only section (no folder on disk, so nowhere to upload a file).
        await _s.B.Binder.CreateSectionAsync(OnlineModule.Sop, "Training", null);
    }

    public Task DisposeAsync() { _s.Dispose(); return Task.CompletedTask; }

    private async Task WriteDocAsync(string relPath, byte[] bytes)
    {
        var full = Path.Combine(_s.B.DocsRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, bytes);
    }

    private FolderSections Folders => new(_s.B.SectionTree);

    private async Task<int> FolderIdAsync(LibraryArea area, SectionPath path)
    {
        await using var db = _s.B.CatalogDb.CreateDbContext();
        int? parent = null;
        var id = 0;
        foreach (var name in path.Segments)
        {
            id = area == LibraryArea.Docs
                ? await db.DocumentCategories.Where(c => c.ParentId == parent && c.Name == name).Select(c => c.Id).SingleAsync()
                : await db.SopCategories.Where(c => c.ParentId == parent && c.Name == name).Select(c => c.Id).SingleAsync();
            parent = id;
        }
        return id;
    }

    /// <summary>The href of the section's row in the left-hand tree, opening its parents as a person would.</summary>
    private async Task<string> TreeHrefAsync(LibraryArea area, SectionPath path)
    {
        _selection.Follow(Origin + LibraryLinks.Home(area));
        var tree = new SectionTreeViewModel(_s.B.SectionTree, _selection, new NoLooks());
        await tree.LoadAsync();
        for (var p = path.Parent; p is { IsRoot: false }; p = p.Parent) tree.Toggle(p);
        return tree.Rows.Single(r => r.Node.Path == path).Href;
    }

    /// <summary>What the middle column shows after following <paramref name="href"/>: its items and its Upload actions.</summary>
    private async Task<(string[] Items, string[] Uploads)> OpenAsync(string href)
    {
        _selection.Follow(Origin + href);
        var contents = new SectionContentsViewModel(_s.B.SectionContents, _selection, _s.B.Links);
        await contents.LoadAsync();
        var items = contents.Groups.SelectMany(g => g.Items).Select(i => $"{i.Title} -> {i.Href}").Order().ToArray();
        return (items, contents.UploadHref is { } upload ? [upload] : []);
    }

    private sealed class NoLooks : IFolderLooks
    {
        public Task<IReadOnlyDictionary<int, FolderLook>> ForAreaAsync(LibraryArea area)
            => Task.FromResult<IReadOnlyDictionary<int, FolderLook>>(new Dictionary<int, FolderLook>());
    }

    public static TheoryData<LibraryArea, string, string> SyncedSections => new()
    {
        { LibraryArea.Sops, "Surgery", "/sops/category/" },
        { LibraryArea.Sops, "Surgery/Forms", "/sops/category/" },
        { LibraryArea.Docs, "Policies", "/documents/category/" },
        { LibraryArea.Docs, "Policies/Forms", "/documents/category/" },
    };

    [Theory]
    [MemberData(nameof(SyncedSections))]
    public async Task TreeCardAndOldBookmark_OpenTheSameSection_WithOneUpload(LibraryArea area, string path, string bookmarkPrefix)
    {
        var section = SectionPath.Of(path.Split('/'));
        var folderId = await FolderIdAsync(area, section);

        var fromTree = await TreeHrefAsync(area, section);
        var fromCard = (await Folders.HrefsAsync(area))[folderId];                                  // FileHome and Favorites cards
        var fromBookmark = await Folders.BookmarkHrefAsync($"{Origin}{bookmarkPrefix}{folderId}", folderId); // CategoryView redirect

        Assert.Equal(LibraryLinks.SectionHref(new SectionKey(area, section)), fromTree);
        Assert.Equal(fromTree, fromCard);
        Assert.Equal(fromTree, fromBookmark);

        var tree = await OpenAsync(fromTree);
        var card = await OpenAsync(fromCard!);
        var bookmark = await OpenAsync(fromBookmark!);
        Assert.NotEmpty(tree.Items);
        Assert.Equal(tree.Items, card.Items);
        Assert.Equal(tree.Items, bookmark.Items);

        // Exactly one Upload, into this section's own folder, the same from every way in.
        var upload = Assert.Single(tree.Uploads);
        Assert.Contains($"categoryId={folderId}&", upload);
        Assert.Equal([upload], card.Uploads);
        Assert.Equal([upload], bookmark.Uploads);
    }

    [Fact]
    public async Task TheDocsSection_MergesTheBinderPageAndTheFile_FromEveryWayIn()
    {
        var id = await FolderIdAsync(LibraryArea.Docs, Policies);
        var (items, _) = await OpenAsync((await Folders.BookmarkHrefAsync($"{Origin}/documents/category/{id}", id))!);
        Assert.Contains(items, i => i.StartsWith("Remote work -> /online/documents/page/"));
        Assert.Contains(items, i => i.StartsWith("Leave policy -> /documents/"));
    }

    [Theory]
    [InlineData(LibraryArea.Sops, "Training")]
    [InlineData(LibraryArea.Docs, "Handbook")]
    public async Task ABinderOnlySection_HasNoUpload_AndNoCardOrBookmark(LibraryArea area, string name)
    {
        var section = SectionPath.Of(name);
        var (_, uploads) = await OpenAsync(await TreeHrefAsync(area, section));
        Assert.Empty(uploads);

        // It has no catalog folder, so no start-page card or folder bookmark can point at it.
        Assert.DoesNotContain(LibraryLinks.SectionHref(new SectionKey(area, section)), (await Folders.HrefsAsync(area)).Values);
    }

    [Fact]
    public async Task TheAreaStartPage_HasNoUpload()
    {
        var (_, uploads) = await OpenAsync(LibraryLinks.SectionHref(new SectionKey(LibraryArea.Sops, SectionPath.Root)));
        Assert.Empty(uploads);
    }

    [Fact]
    public async Task ABookmarkReadsItsAreaFromTheAddress_AndAMissingFolderGoesNowhere()
    {
        var surgery = await FolderIdAsync(LibraryArea.Sops, LibraryScene.Surgery);
        var policies = await FolderIdAsync(LibraryArea.Docs, Policies);

        Assert.Equal(LibraryLinks.SectionHref(new SectionKey(LibraryArea.Sops, LibraryScene.Surgery)),
            await Folders.BookmarkHrefAsync($"{Origin}/sops/category/{surgery}", surgery));
        Assert.Equal(LibraryLinks.SectionHref(new SectionKey(LibraryArea.Docs, Policies)),
            await Folders.BookmarkHrefAsync($"{Origin}/documents/category/{policies}", policies));

        // An ID that no longer exists: the page says "This folder no longer exists".
        Assert.Null(await Folders.BookmarkHrefAsync($"{Origin}/sops/category/9999", 9999));
        Assert.Null(await Folders.BookmarkHrefAsync($"{Origin}/documents/category/9999", 9999));
    }
}
