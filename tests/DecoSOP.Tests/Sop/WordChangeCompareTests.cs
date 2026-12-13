using DecoSOP.Components.SopWorkflow;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using DecoSOP.Services.Users;
using Sop.Application.Commands.PrepareArchiveBatch;
using Sop.Application.Queries.GetWordRevision;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// The Word change screen shows the changed Word original itself, at exactly the revision being
/// decided on, while the ordinary Library address still leads to the official page (spec §6.2, §6.6).
/// </summary>
public sealed class WordChangeCompareTests : IDisposable
{
    private const string Original = "Dept/A.docx";
    private static readonly byte[] Changed = SopBinder.Docx("Wear gloves", "New step");
    private readonly SopBinder _b = new();

    public void Dispose() => _b.Dispose();

    private string FullPath => Path.Combine(_b.Root, "Dept", "A.docx");
    private CatalogSourceFiles Files => new(_b.CatalogDb, () => _b.Root);

    [Fact]
    public async Task TheScreenLinksToTheWordFileItself_AndTheLibraryAddressStillLeadsToTheOfficialPage()
    {
        var (sop, file) = await OfficialWithChangedWordAsync();
        var vm = await ViewModelAsync(sop.SopId);

        Assert.True(vm.CanDecide);
        Assert.Equal($"/api/sops/{file}/download", vm.WordDownloadHref);
        Assert.Equal(WordRevisionPreview.IsSupported ? $"/api/sops/{file}/word-revision/{SourceHash.Of(Changed)}" : null, vm.WordPreviewSrc);
        Assert.Contains("Wear gloves", vm.Html);       // the official page is loaded beside it
        Assert.DoesNotContain("New step", vm.Html);

        // Ordinary navigation: /sops/{id} and the Library list go to the official page.
        Assert.Equal(sop.PageId, (await _b.Lookup.ForSourceAsync(file))!.PageId);
        // The file behind the screen's links is the changed original: not retired, and these bytes.
        Assert.False(await _b.RetiredCheck.IsRetiredFileAsync(global::Library.Domain.LibraryArea.Sops, file));
        Assert.Equal(Changed, (await Files.ReadAsync(file)).Bytes);
    }

    [Fact]
    public async Task ThePreview_IsMadeFromExactlyTheRevisionAskedFor()
    {
        var (_, file) = await OfficialWithChangedWordAsync();
        var converted = new List<byte[]>();
        var preview = new WordRevisionPreview(Files, async (path, name) =>
        {
            converted.Add(await File.ReadAllBytesAsync(path));
            Assert.Contains(SourceHash.Of(Changed), name);   // kept under its fingerprint, so never out of date
            return "made.pdf";
        });

        Assert.Equal((RevisionPreviewStatus.Ready, "made.pdf"), await preview.GetPdfAsync(file, SourceHash.Of(Changed)));
        Assert.Equal(Changed, Assert.Single(converted));

        // Saved again since the screen was opened: never shown as the revision being decided on.
        await File.WriteAllBytesAsync(FullPath, SopBinder.Docx("Something else"));
        Assert.Equal((RevisionPreviewStatus.ChangedAgain, null), await preview.GetPdfAsync(file, SourceHash.Of(Changed)));
        File.Delete(FullPath);
        Assert.Equal((RevisionPreviewStatus.Unavailable, null), await preview.GetPdfAsync(file, SourceHash.Of(Changed)));
        Assert.Single(converted);
    }

    [Fact]
    public async Task AFileTheServerCannotShow_SaysSo()
    {
        var (_, file) = await OfficialWithChangedWordAsync();
        var preview = new WordRevisionPreview(Files, (_, _) => Task.FromResult<string?>(null));
        Assert.Equal((RevisionPreviewStatus.NotConverted, null), await preview.GetPdfAsync(file, SourceHash.Of(Changed)));

        // A first failure alone is tried once more.
        var tries = 0;
        var second = new WordRevisionPreview(Files, (_, _) => Task.FromResult(++tries == 1 ? null : "made.pdf"));
        Assert.Equal((RevisionPreviewStatus.Ready, "made.pdf"), await second.GetPdfAsync(file, SourceHash.Of(Changed)));
    }

    private async Task<(SopRecord Sop, int File)> OfficialWithChangedWordAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FullPath)!);
        await File.WriteAllBytesAsync(FullPath, SopBinder.Docx("Wear gloves"));
        await _b.SyncAsync();
        Assert.Equal(0, await WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]));
        var id = (await _b.Reader.GetBySourcePathAsync(Original))!.SopId;
        Assert.True((await _b.ReviewAsync(id)).Succeeded);
        Assert.True((await _b.GoLiveAsync(id)).Succeeded);
        await File.WriteAllBytesAsync(FullPath, Changed);
        await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k1", "Pat"));   // finds the change
        var sop = (await _b.Reader.GetByIdAsync(id))!;
        Assert.Equal((SopState.Official, SourceProblem.Changed), (sop.State, sop.Exception));
        return (sop, sop.SourceCatalogId!.Value);
    }

    private async Task<SourceChangeViewModel> ViewModelAsync(int sopId)
    {
        var identity = _b.Identity();
        var vm = new SourceChangeViewModel(new GetWordRevisionQueryHandler(_b.Reader, _b.Catalog), _b.Incorporate, _b.Decline, _b.Binder,
            new CurrentProfile(new AppUserService(_b.CatalogDb, identity), identity));
        await vm.LoadAsync(sopId);
        return vm;
    }
}
