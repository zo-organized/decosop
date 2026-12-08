using DecoSOP.Components.Library;
using Library.Application.Abstractions;
using Library.Application.Commands.CreateSubfolder;
using Library.Application.Queries.GetSectionContents;
using Library.Domain;
using Xunit;

namespace DecoSOP.Tests.Library;

/// <summary>"New subfolder": the name rule, the command handler and the view model, on fakes only.</summary>
public sealed class LibrarySubfolderTests
{
    private const string Origin = "http://decolibrary";
    private static readonly SectionPath Surgery = SectionPath.Of("Surgery");
    private static readonly SectionPath SurgeryForms = SectionPath.Of("Surgery", "Forms");
    private static readonly SectionPath FrontDeskForms = SectionPath.Of("Front desk", "Forms");
    private static readonly SectionPath Training = SectionPath.Of("Training");     // Binder only

    private readonly FakeLibraryWorld _w = new();
    private readonly FakeFolders _folders;

    public LibrarySubfolderTests()
    {
        foreach (var (area, path, id) in new[]
        {
            (LibraryArea.Sops, Surgery, 1), (LibraryArea.Sops, SurgeryForms, 2),
            (LibraryArea.Sops, SectionPath.Of("Front desk"), 3), (LibraryArea.Sops, FrontDeskForms, 4),
            (LibraryArea.Docs, SectionPath.Of("Policies"), 1),
        })
            _w.Folders.Add((area, new SectionFolder(path, id)));
        _w.Sections.Add((LibraryArea.Sops, Training));
        _w.Sections.Add((LibraryArea.Docs, SectionPath.Of("Handbook")));
        _folders = new FakeFolders(_w);
    }

    private CreateSubfolderCommandHandler Handler => new(_folders);
    private static SectionKey Sops(SectionPath p) => new(LibraryArea.Sops, p);

    // ---- The name rule (domain) ----

    [Theory]
    [InlineData("", "Type a name")]
    [InlineData("   ", "Type a name")]
    [InlineData("a/b", "can't contain")]
    [InlineData(@"..\escape", "can't contain")]
    [InlineData("What?", "can't contain")]
    [InlineData("..", "full stop")]
    [InlineData("Notes.", "full stop")]
    [InlineData("CON", "reserves")]
    [InlineData("nul.txt", "reserves")]
    [InlineData("desktop.ini", "reserves")]
    public void ANameWindowsOrOneDriveWouldRefuse_GetsAClearReason(string name, string reason)
        => Assert.Contains(reason, FolderNameRules.Problem(name));

    [Fact]
    public void TheLengthLimitIs200Characters_AsToday()
    {
        Assert.Null(FolderNameRules.Problem(new string('a', 200)));
        Assert.Contains("200 characters or fewer", FolderNameRules.Problem(new string('a', 201)));
        Assert.Null(FolderNameRules.Problem("  Checklists 2026 (draft)  "));
    }

    [Fact]
    public void ANameIsTakenIgnoringCaseAndSpaces()
    {
        Assert.True(FolderNameRules.IsTaken(["Forms", "Logs"], "  forms "));
        Assert.False(FolderNameRules.IsTaken(["Forms", "Logs"], "Form"));
    }

    // ---- The command handler ----

    [Fact]
    public async Task ItCreatesInsideTheSelectedSectionsOwnFolder_TheExactParent()
    {
        var result = await Handler.HandleAsync(new CreateSubfolderCommand(Sops(SurgeryForms), "  Checklists "));

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal((LibraryArea.Sops, 2, "Checklists"), Assert.Single(_folders.Created));   // Surgery's Forms, not Front desk's (4)
        Assert.Equal(Sops(SurgeryForms.Child("Checklists")), result.Created);
        Assert.Equal("Folder \"Checklists\" created in \"Forms\".", result.Message);
    }

    [Fact]
    public async Task ADuplicateName_SaysSo_AndCreatesNothing()
    {
        var result = await Handler.HandleAsync(new CreateSubfolderCommand(Sops(Surgery), "FORMS"));

        Assert.False(result.Succeeded);
        Assert.Equal("\"Surgery\" already has a folder named \"FORMS\". Choose another name.", result.Message);
        Assert.Empty(_folders.Created);
    }

    [Fact]
    public async Task ABadName_SaysWhy_AndCreatesNothing()
    {
        var result = await Handler.HandleAsync(new CreateSubfolderCommand(Sops(Surgery), "a/b"));
        Assert.False(result.Succeeded);
        Assert.Contains("can't contain", result.Message);
        Assert.Empty(_folders.Created);
    }

    [Fact]
    public async Task ABinderOnlySectionOrTheTopLevel_CantHaveASyncedFolderMadeInIt()
    {
        var binderOnly = await Handler.HandleAsync(new CreateSubfolderCommand(Sops(Training), "Week 1"));
        Assert.False(binderOnly.Succeeded);
        Assert.Contains("no synced folder", binderOnly.Message);

        var top = await Handler.HandleAsync(new CreateSubfolderCommand(Sops(SectionPath.Root), "Week 1"));
        Assert.False(top.Succeeded);
        Assert.Empty(_folders.Created);
    }

    // ---- The view model ----

    private (LibrarySelection Selection, SectionContentsViewModel Contents, NewSubfolderViewModel NewSub) Column()
    {
        var selection = new LibrarySelection();
        var contents = new SectionContentsViewModel(new GetSectionContentsQueryHandler(_w, _w, _w), selection,
            new LibraryLinks(new OfficeLinkSettings(null, "C:/sops", null, "C:/docs")));
        return (selection, contents, new NewSubfolderViewModel(Handler, contents));
    }

    private static async Task OpenAsync(LibrarySelection selection, SectionContentsViewModel contents, LibraryArea area, SectionPath path)
    {
        selection.Follow(Origin + LibraryLinks.SectionHref(new SectionKey(area, path)));
        await contents.LoadAsync();
    }

    [Theory]
    [InlineData(LibraryArea.Sops, "Surgery/Forms", true)]
    [InlineData(LibraryArea.Docs, "Policies", true)]
    [InlineData(LibraryArea.Sops, "Training", false)]
    [InlineData(LibraryArea.Docs, "Handbook", false)]
    public async Task TheButtonShowsExactlyWhereUploadDoes(LibraryArea area, string path, bool shown)
    {
        var (selection, contents, newSub) = Column();
        await OpenAsync(selection, contents, area, SectionPath.Of(path.Split('/')));
        Assert.Equal(shown, newSub.IsShown);
        Assert.Equal(contents.UploadHref is not null, newSub.IsShown);
    }

    [Fact]
    public async Task CreatingKeepsTheUserInTheSection_AndReloadsIt()
    {
        var (selection, contents, newSub) = Column();
        await OpenAsync(selection, contents, LibraryArea.Sops, SurgeryForms);
        var reads = _w.Reads;

        newSub.Start();
        Assert.True(newSub.IsNaming);
        Assert.Equal("Forms", newSub.ParentName);
        newSub.Name = "Checklists";
        await newSub.CreateAsync();

        Assert.Equal(Sops(SurgeryForms), selection.Section);       // still in Surgery / Forms
        Assert.False(newSub.IsNaming);
        Assert.False(newSub.IsError);
        Assert.Equal("Folder \"Checklists\" created in \"Forms\".", newSub.Message);
        Assert.True(_w.Reads > reads);                            // the middle column was read again
        Assert.Equal((LibraryArea.Sops, 2, "Checklists"), Assert.Single(_folders.Created));
    }

    [Fact]
    public async Task ADuplicateKeepsTheBoxOpen_WithTheReason()
    {
        var (selection, contents, newSub) = Column();
        await OpenAsync(selection, contents, LibraryArea.Sops, Surgery);
        newSub.Start();
        newSub.Name = "forms";
        await newSub.CreateAsync();

        Assert.True(newSub.IsNaming);
        Assert.True(newSub.IsError);
        Assert.Equal("\"Surgery\" already has a folder named \"forms\". Choose another name.", newSub.Message);
        Assert.Empty(_folders.Created);

        // Moving to another section leaves the message behind.
        await OpenAsync(selection, contents, LibraryArea.Sops, FrontDeskForms);
        Assert.Null(newSub.Message);
        Assert.False(newSub.IsNaming);
    }

    /// <summary>Folders on the fake world: each section's own folder and its children by name.</summary>
    private sealed class FakeFolders(FakeLibraryWorld world) : ILibraryFolders
    {
        public List<(LibraryArea Area, int ParentId, string Name)> Created { get; } = [];

        public Task<SubfolderParent?> ParentAsync(SectionKey section, CancellationToken ct = default)
        {
            var folders = world.Folders.Where(f => f.Area == section.Area).Select(f => f.Folder).ToList();
            var own = folders.FirstOrDefault(f => !section.Path.IsRoot && f.Path == section.Path);
            return Task.FromResult(own?.CatalogFolderId is int id
                ? new SubfolderParent(id, folders.Where(f => f.Path.Parent == section.Path).Select(f => f.Path.Name).ToList())
                : null);
        }

        public Task CreateAsync(LibraryArea area, int parentFolderId, string name, CancellationToken ct = default)
        {
            Created.Add((area, parentFolderId, name));
            return Task.CompletedTask;
        }
    }
}
