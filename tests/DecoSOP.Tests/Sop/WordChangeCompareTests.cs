using System.Net;
using DecoSOP.Components.SopWorkflow;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using DecoSOP.Services.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sop.Application.Commands.PrepareArchiveBatch;
using Sop.Application.Commands.RetireSop;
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
        Assert.Equal($"/api/sops/{file}/word-revision/{SourceHash.Of(Changed)}/download", vm.WordDownloadHref);   // with or without LibreOffice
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
        var preview = new WordRevisionPreview(new WordRevisionReader(Files), async (path, name) =>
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
        var preview = new WordRevisionPreview(new WordRevisionReader(Files), (_, _) => Task.FromResult<string?>(null));
        Assert.Equal((RevisionPreviewStatus.NotConverted, null), await preview.GetPdfAsync(file, SourceHash.Of(Changed)));

        // A first failure alone is tried once more.
        var tries = 0;
        var second = new WordRevisionPreview(new WordRevisionReader(Files), (_, _) => Task.FromResult(++tries == 1 ? null : "made.pdf"));
        Assert.Equal((RevisionPreviewStatus.Ready, "made.pdf"), await second.GetPdfAsync(file, SourceHash.Of(Changed)));
    }

    [Fact]
    public async Task TheDownload_IsTheRevisionOnTheScreen_OrAConflict_NeverANewerFile()
    {
        var (sop, file) = await OfficialWithChangedWordAsync();
        await using var app = await HostAsync();
        var saved = File.GetLastWriteTimeUtc(FullPath);
        var screen = await ViewModelAsync(sop.SopId);

        using (var shown = await app.GetAsync(screen.WordDownloadHref!))
        {
            Assert.Equal(HttpStatusCode.OK, shown.StatusCode);
            Assert.Equal(Changed, await shown.Content.ReadAsByteArrayAsync());
            Assert.Equal(("attachment", "A.docx"), (shown.Content.Headers.ContentDisposition!.DispositionType, shown.Content.Headers.ContentDisposition.FileName));
            Assert.Equal("application/vnd.openxmlformats-officedocument.wordprocessingml.document", shown.Content.Headers.ContentType!.MediaType);
            Assert.True(shown.Headers.CacheControl!.NoStore);
        }

        // Saved again while the screen is open, at the same path and with the same modified time.
        var newer = SopBinder.Docx("Wear gloves", "Newer step");
        await File.WriteAllBytesAsync(FullPath, newer);
        File.SetLastWriteTimeUtc(FullPath, saved);
        using (var stale = await app.GetAsync(screen.WordDownloadHref!))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Null(stale.Content.Headers.ContentDisposition);
            Assert.Contains("compare it again", await stale.Content.ReadAsStringAsync());
        }

        var reloaded = await ViewModelAsync(sop.SopId);
        Assert.Equal(newer, await app.Client.GetByteArrayAsync(reloaded.WordDownloadHref));
        Assert.Equal(0, app.Conversions);   // the Word file itself needs no LibreOffice
    }

    [Fact]
    public async Task ASaveAfterTheCheckedRead_DoesNotReachTheDownload()
    {
        var (_, file) = await OfficialWithChangedWordAsync();
        var revision = await new WordRevisionReader(Files).ReadAsync(file, SourceHash.Of(Changed));
        await File.WriteAllBytesAsync(FullPath, SopBinder.Docx("Something else"));
        Assert.Equal((RevisionPreviewStatus.Ready, "A.docx"), (revision.Status, revision.FileName));
        Assert.Equal(SourceHash.Of(Changed), SourceHash.Of(revision.Bytes!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/download")]
    public async Task AFileOrFingerprintThatIsNotThere_IsRefusedTheSameWayOnBothAddresses(string route)
    {
        var (_, file) = await OfficialWithChangedWordAsync();
        await using var app = await HostAsync();
        async Task<HttpStatusCode> StatusAsync(string hash)
        {
            using var answer = await app.GetAsync($"/api/sops/{file}/word-revision/{hash}{route}");
            Assert.True(answer.IsSuccessStatusCode || answer.Content.Headers.ContentDisposition is null);
            return answer.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Conflict, await StatusAsync("not-a-fingerprint"));
        Assert.Equal(HttpStatusCode.Conflict, await StatusAsync(new string('0', 64)));
        File.Delete(FullPath);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(SourceHash.Of(Changed)));
        app.Root = Path.Combine(_b.Root, "offline");
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(SourceHash.Of(Changed)));
        Assert.Equal(0, app.Conversions);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/download")]
    public async Task ARetiredSopsWordFile_IsRefusedWithoutReadingIt(string route)
    {
        var (sop, file) = await OfficialWithChangedWordAsync();
        Assert.True((await _b.Retire.HandleAsync(new RetireSopCommand(sop.PageId, "Rae"))).Succeeded);
        await using var app = await HostAsync();
        using var answer = await app.GetAsync($"/api/sops/{file}/word-revision/{SourceHash.Of(Changed)}{route}");
        Assert.Equal(HttpStatusCode.Gone, answer.StatusCode);
        Assert.Equal(0, app.Reads);
    }

    /// <summary>The app's own addresses for a Word revision, on a real web server over this test's SOPs.</summary>
    private async Task<RevisionHost> HostAsync()
    {
        var host = new RevisionHost(_b.Root);
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_b.RetiredCheck);
        builder.Services.AddSingleton(new WordRevisionReader(new CatalogSourceFiles(_b.CatalogDb, host.ReadRoot)));
        builder.Services.AddSingleton(sp => new WordRevisionPreview(sp.GetRequiredService<WordRevisionReader>(), host.ConvertAsync));
        var app = builder.Build();
        app.MapWordRevisions();
        await app.StartAsync();
        host.Started(app);
        return host;
    }

    private sealed class RevisionHost(string root) : IAsyncDisposable
    {
        private WebApplication _app = null!;

        public string Root { get; set; } = root;
        public int Reads { get; private set; }
        public int Conversions { get; private set; }
        public HttpClient Client { get; private set; } = null!;

        public string ReadRoot() { Reads++; return Root; }
        public Task<string?> ConvertAsync(string path, string name) { Conversions++; return Task.FromResult<string?>(null); }
        public void Started(WebApplication app) => (_app, Client) = (app, new HttpClient { BaseAddress = new Uri(app.Urls.Single()) });
        public Task<HttpResponseMessage> GetAsync(string path) => Client.GetAsync(path);

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync();
        }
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
