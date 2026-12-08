using DecoSOP.Components.Library;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using Library.Application.Commands.CreateSubfolder;
using Library.Application.Queries.GetSectionTree;
using Library.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>The folder services' roots are process-wide, so these tests never run beside another.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FolderRootsCollection { public const string Name = "Folder roots"; }

/// <summary>
/// "New subfolder" end to end on a temp folder: the command, the host adapter and today's
/// folder-creation service make the real folder and its catalog row; the tree and the middle
/// column show it under exactly the selected section; the user stays where they were.
/// </summary>
[Collection(FolderRootsCollection.Name)]
public sealed class LibrarySubfolderDiskTests : IAsyncLifetime
{
    private const string Origin = "http://decolibrary";
    private static readonly SectionPath Policies = SectionPath.Of("Policies");

    private LibraryScene _s = null!;
    private AppDbContext _db = null!;
    private readonly LibrarySelection _selection = new();
    private string? _sopRoot, _docRoot;
    private readonly List<SyncScope> _notified = [];

    public async Task InitializeAsync()
    {
        _s = await LibraryScene.CreateAsync();
        (_sopRoot, _docRoot) = (SopFileService.SyncRoot, DocumentService.SyncRoot);
        SopFileService.SyncRoot = _s.B.Root;
        DocumentService.SyncRoot = _s.B.DocsRoot;

        var policy = Path.Combine(_s.B.DocsRoot, "Policies", "Leave policy.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(policy)!);
        await File.WriteAllBytesAsync(policy, [1, 2]);
        await _s.B.SyncDocsAsync();
        await _s.B.Binder.CreateSectionAsync(OnlineModule.Sop, "Training", null);
        await _s.B.Binder.CreateSectionAsync(OnlineModule.Doc, "Handbook", null);

        _s.B.Sync.OnReconciled += scope => { _notified.Add(scope); return Task.CompletedTask; };
        _db = _s.B.CatalogDb.CreateDbContext();
    }

    public async Task DisposeAsync()
    {
        (SopFileService.SyncRoot, DocumentService.SyncRoot) = (_sopRoot, _docRoot);
        await _db.DisposeAsync();
        _s.Dispose();
    }

    /// <summary>The services as one Blazor circuit has them: one scoped catalog context, shared under the page's lock.</summary>
    private CreateSubfolderCommandHandler Handler()
    {
        var sops = new SopFileService(_db);
        var docs = new DocumentService(_db);
        var cache = new DataCacheService(sops, docs, new UserPreferenceService(_db, _s.B.Identity()), _db);
        return new CreateSubfolderCommandHandler(new CatalogFolders(_s.B.CatalogDb, sops, docs, cache, _s.B.Sync));
    }

    private (SectionContentsViewModel Contents, NewSubfolderViewModel NewSub) Column()
    {
        var contents = new SectionContentsViewModel(_s.B.SectionContents, _selection, _s.B.Links);
        return (contents, new NewSubfolderViewModel(Handler(), contents));
    }

    private async Task OpenAsync(SectionContentsViewModel contents, LibraryArea area, SectionPath path)
    {
        _selection.Follow(Origin + LibraryLinks.SectionHref(new SectionKey(area, path)));
        await contents.LoadAsync();
    }

    private async Task<int> SopFolderIdAsync(SectionPath path)
    {
        int? parent = null;
        var id = 0;
        foreach (var name in path.Segments)
            parent = id = await _db.SopCategories.AsNoTracking().Where(c => c.ParentId == parent && c.Name == name).Select(c => c.Id).SingleAsync();
        return id;
    }

    [Fact]
    public async Task UnderANestedSection_TheFolderIsMadeUnderExactlyThatParent_AndTheUserStaysThere()
    {
        var (contents, newSub) = Column();
        await OpenAsync(contents, LibraryArea.Sops, LibraryScene.SurgeryForms);
        Assert.True(newSub.IsShown);

        newSub.Start();
        newSub.Name = "Checklists";
        await newSub.CreateAsync();
        Assert.False(newSub.IsError, newSub.Message);
        Assert.Equal("Folder \"Checklists\" created in \"Forms\".", newSub.Message);

        // On disk and in the catalog: Surgery / Forms, not Front desk / Forms (both are called "Forms").
        Assert.True(Directory.Exists(Path.Combine(_s.B.Root, "Surgery", "Forms", "Checklists")));
        Assert.False(Directory.Exists(Path.Combine(_s.B.Root, "Front desk", "Forms", "Checklists")));
        var surgeryForms = await SopFolderIdAsync(LibraryScene.SurgeryForms);
        var row = await _db.SopCategories.AsNoTracking().SingleAsync(c => c.Name == "Checklists");
        Assert.Equal(surgeryForms, row.ParentId);

        // The tree has it under that parent; open trees and lists were told to refresh.
        var tree = await _s.B.SectionTree.HandleAsync(new GetSectionTreeQuery(LibraryArea.Sops));
        var node = tree.Find(LibraryScene.SurgeryForms.Child("Checklists"));
        Assert.Equal(row.Id, node?.CatalogFolderId);
        Assert.Contains(node!, tree.Find(LibraryScene.SurgeryForms)!.Children);
        Assert.Contains(SyncScope.Sop, _notified);

        // The user is still in Surgery / Forms, with its contents reloaded.
        Assert.Equal(new SectionKey(LibraryArea.Sops, LibraryScene.SurgeryForms), _selection.Section);
        Assert.Equal(_selection.Section, contents.Contents!.Key);

        // The next folder sync pass keeps it as it is (same row, no duplicate).
        await _s.B.SyncAsync();
        Assert.Equal(row.Id, (await _db.SopCategories.AsNoTracking().SingleAsync(c => c.Name == "Checklists")).Id);
    }

    [Fact]
    public async Task ADuplicateName_GivesClearFeedback_AndCreatesNothing()
    {
        var (contents, newSub) = Column();
        await OpenAsync(contents, LibraryArea.Sops, LibraryScene.Surgery);
        var before = await _db.SopCategories.CountAsync();
        var dirsBefore = Directory.GetDirectories(Path.Combine(_s.B.Root, "Surgery"));

        newSub.Start();
        newSub.Name = "forms";                 // "Forms" already exists, in another case
        await newSub.CreateAsync();
        Assert.True(newSub.IsError);
        Assert.Equal("\"Surgery\" already has a folder named \"forms\". Choose another name.", newSub.Message);

        // A folder already on disk that the sync hasn't recorded yet counts too.
        Directory.CreateDirectory(Path.Combine(_s.B.Root, "Surgery", "Archive"));
        newSub.Name = "ARCHIVE";
        await newSub.CreateAsync();
        Assert.True(newSub.IsError);
        Assert.Contains("already has a folder named \"ARCHIVE\"", newSub.Message);

        Assert.Equal(before, await _db.SopCategories.CountAsync());
        Assert.Equal(dirsBefore.Length + 1, Directory.GetDirectories(Path.Combine(_s.B.Root, "Surgery")).Length);   // only the one made above
        Assert.Empty(_notified);
        Assert.Equal(new SectionKey(LibraryArea.Sops, LibraryScene.Surgery), _selection.Section);
    }

    [Fact]
    public async Task InDocs_TheFolderGoesIntoTheDocsFolder()
    {
        var (contents, newSub) = Column();
        await OpenAsync(contents, LibraryArea.Docs, Policies);
        Assert.True(newSub.IsShown);
        newSub.Start();
        newSub.Name = "Forms";
        await newSub.CreateAsync();

        Assert.False(newSub.IsError, newSub.Message);
        Assert.True(Directory.Exists(Path.Combine(_s.B.DocsRoot, "Policies", "Forms")));
        Assert.False(Directory.Exists(Path.Combine(_s.B.Root, "Policies")));
        var policies = await _db.DocumentCategories.AsNoTracking().SingleAsync(c => c.Name == "Policies" && c.ParentId == null);
        Assert.True(await _db.DocumentCategories.AnyAsync(c => c.Name == "Forms" && c.ParentId == policies.Id));
        Assert.Contains(SyncScope.Doc, _notified);
    }

    [Theory]
    [InlineData(LibraryArea.Sops, "Training")]
    [InlineData(LibraryArea.Docs, "Handbook")]
    public async Task ABinderOnlySection_DoesNotOfferTheSyncedFolderAction(LibraryArea area, string name)
    {
        var (contents, newSub) = Column();
        await OpenAsync(contents, area, SectionPath.Of(name));
        Assert.False(newSub.IsShown);
        Assert.Null(contents.UploadHref);

        // Even if asked directly, nothing is made.
        var result = await Handler().HandleAsync(new CreateSubfolderCommand(new SectionKey(area, SectionPath.Of(name)), "Week 1"));
        Assert.False(result.Succeeded);
        Assert.False(Directory.Exists(Path.Combine(area == LibraryArea.Docs ? _s.B.DocsRoot : _s.B.Root, name)));
    }
}
