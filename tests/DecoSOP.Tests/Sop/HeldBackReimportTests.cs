using DecoSOP.Components.SopWorkflow;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using DecoSOP.Services.Users;
using Sop.Application;
using Sop.Application.Abstractions;
using Sop.Application.Commands.MarkNotSop;
using Sop.Application.Commands.PublishHeldBackSop;
using Sop.Application.Commands.ReimportHeldBackSop;
using Sop.Application.Commands.RetireSop;
using Sop.Application.Commands.SaveSopPage;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// A named holdback whose Word file changes after go-live (Jennifer, 2026-12-13): the reviewer
/// re-imports it into the same SOP and page, then reviews and publishes it on its own. Nothing else
/// can be imported after go-live. Real Word files, catalog, importer, converter and SQLite Binder.
/// </summary>
public sealed class HeldBackReimportTests : IDisposable
{
    private const string HeldPath = "Dept/Held.docx";
    private readonly SopBinder _b = new();

    public void Dispose() => _b.Dispose();

    [Fact]
    public async Task AChangedHoldback_IsReimportedIntoTheSamePage_ThenReviewedAndPublishedOnItsOwn()
    {
        var (held, _) = await LiveAsync();
        Assert.True((await _b.ReviewAsync(held)).Succeeded);   // reviewed against the old Word file
        var before = await SopAsync(held);
        var pages = await _b.CountAsync("Pages");

        await WriteAsync(HeldPath, "Wear gloves", "New: check the strip");
        await _b.SyncAsync();
        Assert.Equal(1, await RunImporterAsync());   // the general importer stays closed
        Assert.False((await PublishAsync(held)).Succeeded);

        var result = await ReimportAsync(held);

        Assert.True(result.Succeeded, result.Message);
        var after = await SopAsync(held);
        Assert.Equal((before.SopId, before.PageId, before.SourceHash), (after.SopId, after.PageId, after.SourceHash));
        Assert.Equal((SopState.Flagged, "Rae"), (after.State, after.FlaggedBy));
        Assert.Null(after.ReviewedHash);
        Assert.Null(after.ReviewedPageVersion);
        Assert.Contains("check the strip", (await _b.PageAsync(after.PageId)).Html);
        Assert.Equal(pages, await _b.CountAsync("Pages"));
        Assert.Equal(1, await _b.CountAsync("PageVersions", $"PageId = {after.PageId}"));   // the earlier conversion is kept
        await AssertWordIsOfficialAsync(held);

        // A retried click changes nothing.
        var version = (await _b.PageAsync(after.PageId)).Version;
        Assert.Equal(ReimportHeldBackSopCommandHandler.Unchanged, (await ReimportAsync(held)).Message);
        Assert.Equal(version, (await _b.PageAsync(after.PageId)).Version);

        Assert.True((await _b.ReviewAsync(held)).Succeeded);
        await AssertWordIsOfficialAsync(held);
        Assert.True((await PublishAsync(held)).Succeeded);
        var official = await SopAsync(held);
        Assert.Equal(SopState.Official, official.State);
        Assert.Contains("check the strip", Assert.Single(await _b.Reader.GetOfficialVersionsAsync(held)).Html);
        Assert.NotNull(await _b.Lookup.ForSourceAsync(official.SourceCatalogId!.Value));
    }

    [Fact]
    public async Task ReviewImports_OffersTheReimport_AndSaysWhatToDoWhenTheWordFileChanged()
    {
        var (held, _) = await LiveAsync();
        var vm = ViewModel();
        await vm.SelectAsync(null);
        var row = Assert.Single(vm.Imports!.Rows);
        Assert.True(vm.CanReimport(row));

        await WriteAsync(HeldPath, "Wear gloves", "Changed");
        await vm.MarkReviewedAsync(row);
        Assert.Contains(SopMessages.HeldBackWordChanged, vm.Message);   // not "run the importer", which is closed

        await vm.ReimportAsync(Assert.Single(vm.Imports!.Rows));
        Assert.Contains("is re-imported", vm.Message);
        await vm.MarkReviewedAsync(Assert.Single(vm.Imports!.Rows));
        Assert.Equal(SopState.Reviewed, (await SopAsync(held)).State);
    }

    [Theory]
    [InlineData("official")]
    [InlineData("published holdback")]
    [InlineData("retired")]
    [InlineData("not an SOP")]
    [InlineData("new file")]
    public async Task AnythingThatIsNotAHoldback_IsRefused_AndNothingIsWritten(string what)
    {
        var (held, live) = await LiveAsync();
        var target = what == "official" ? live : held;
        switch (what)
        {
            case "published holdback":
                Assert.True((await _b.ReviewAsync(held)).Succeeded);
                Assert.True((await PublishAsync(held)).Succeeded);
                break;
            case "retired":
                Assert.True((await _b.Retire.HandleAsync(new RetireSopCommand((await SopAsync(held)).PageId, "Rae"))).Succeeded);
                break;
            case "not an SOP":
                Assert.True((await _b.NotSop.HandleAsync(new MarkNotSopCommand(held, 1, "Rae"))).Succeeded);
                break;
        }
        if (what == "new file")
        {
            // There is no way to name a file: the command takes an SOP, and the importer is closed.
            await WriteAsync("Dept/New.docx", "Brand new");
            await _b.SyncAsync();
            target = 9999;
        }
        else
            await WriteAsync((await SopAsync(target)).SourceRelativePath!, "Changed");
        var (pages, versions, sops) = await CountsAsync();

        var page = what == "new file" ? 1 : await PageVersionAsync(target);
        var result = await _b.Reimport.HandleAsync(new ReimportHeldBackSopCommand(target, (await _b.Reader.GetByIdAsync(target))?.CurrentConvertedHash ?? "", page, "Rae"));

        Assert.False(result.Succeeded);
        Assert.Equal(1, await RunImporterAsync());
        Assert.Equal((pages, versions, sops), await CountsAsync());
        Assert.Null(await _b.Reader.GetBySourcePathAsync("Dept/New.docx"));
    }

    [Fact]
    public async Task BeforeGoLive_ItIsRefused()
    {
        await WriteAsync(HeldPath, "Wear gloves");
        await _b.SyncAsync();
        Assert.Equal(0, await RunImporterAsync());
        var sop = (await _b.Reader.GetBySourcePathAsync(HeldPath))!.SopId;
        await WriteAsync(HeldPath, "Changed");
        Assert.Equal(SopMessages.MigrationOpen, (await ReimportAsync(sop)).Message);
    }

    [Fact]
    public async Task AWorkingCopyEditedMeanwhile_IsNotOverwritten()
    {
        var (held, _) = await LiveAsync();
        var shown = await SopAsync(held);
        var page = await _b.PageAsync(shown.PageId);
        await _b.Flag.HandleAsync(new(held, "Sam"));
        Assert.True((await _b.Save.HandleAsync(new SaveSopPageCommand(page.Id, page.SectionId, page.Title, "<p>Hand fix</p>", page.Version, false, "Sam"))).Succeeded);
        await WriteAsync(HeldPath, "Changed");

        var result = await _b.Reimport.HandleAsync(new ReimportHeldBackSopCommand(held, shown.CurrentConvertedHash!, page.Version, "Rae"));

        Assert.Equal(SopOutcome.Stale, result.Outcome);
        Assert.Equal("<p>Hand fix</p>", (await _b.PageAsync(page.Id)).Html);
    }

    [Theory]
    [InlineData("missing", SopOutcome.SourceCheckFailed)]
    [InlineData("damaged", SopOutcome.Refused)]
    [InlineData("offline", SopOutcome.SourceCheckFailed)]
    public async Task AWordFileThatCannotBeConverted_LeavesTheSopAsItWas(string how, SopOutcome expected)
    {
        var (held, _) = await LiveAsync();
        Assert.True((await _b.ReviewAsync(held)).Succeeded);
        var version = await PageVersionAsync(held);
        if (how == "missing") File.Delete(Full(HeldPath));
        if (how == "damaged") await File.WriteAllTextAsync(Full(HeldPath), "not a Word file");
        if (how == "offline") Directory.Move(_b.Root, _b.Root + "-offline");

        var result = await ReimportAsync(held);

        Assert.Equal(expected, result.Outcome);
        Assert.Equal((SopState.Reviewed, version), ((await SopAsync(held)).State, await PageVersionAsync(held)));
        if (how == "offline") Assert.Equal(SourceProblem.Unreadable, result.Problem);
    }

    [Fact]
    public async Task AFailedWrite_RollsBackThePageAndTheReview()
    {
        var (held, _) = await LiveAsync();
        Assert.True((await _b.ReviewAsync(held)).Succeeded);
        var version = await PageVersionAsync(held);
        await WriteAsync(HeldPath, "Changed");
        await _b.ExecAsync("""CREATE TRIGGER test_fail_reimport BEFORE UPDATE OF "ConvertedHash" ON "SopRecords" BEGIN SELECT RAISE(ABORT, 'injected failure'); END;""");

        await Assert.ThrowsAnyAsync<Exception>(() => ReimportAsync(held));
        Assert.Equal((SopState.Reviewed, version), ((await SopAsync(held)).State, await PageVersionAsync(held)));

        await _b.ExecAsync("DROP TRIGGER test_fail_reimport;");
        Assert.True((await ReimportAsync(held)).Succeeded);
    }

    // ---- helpers ----

    /// <summary>Two imported SOPs; go-live published one and held the other back.</summary>
    private async Task<(int Held, int Live)> LiveAsync()
    {
        await WriteAsync(HeldPath, "Wear gloves");
        await WriteAsync("Dept/Live.docx", "Wash hands");
        await _b.SyncAsync();
        Assert.Equal(0, await RunImporterAsync());
        var live = (await _b.Reader.GetBySourcePathAsync("Dept/Live.docx"))!.SopId;
        Assert.True((await _b.ReviewAsync(live)).Succeeded);
        Assert.True((await _b.GoLiveAsync(live)).Succeeded);
        return ((await _b.Reader.GetBySourcePathAsync(HeldPath))!.SopId, live);
    }

    private string Full(string rel) => Path.Combine(_b.Root, rel.Replace('/', Path.DirectorySeparatorChar));

    private async Task WriteAsync(string rel, params string[] paragraphs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(rel))!);
        await File.WriteAllBytesAsync(Full(rel), SopBinder.Docx(paragraphs));
    }

    private Task<int> RunImporterAsync()
        => WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]);

    private async Task<SopRecord> SopAsync(int id) => (await _b.Reader.GetByIdAsync(id))!;
    private async Task<int> PageVersionAsync(int id) => (await _b.PageAsync((await SopAsync(id)).PageId)).Version;

    private async Task<SopResult> ReimportAsync(int id)
        => await _b.Reimport.HandleAsync(new ReimportHeldBackSopCommand(id, (await SopAsync(id)).CurrentConvertedHash!, await PageVersionAsync(id), "Rae"));

    private async Task<SopResult> PublishAsync(int id)
    {
        var sop = await SopAsync(id);
        return await _b.PublishHeldBack.HandleAsync(new PublishHeldBackSopCommand(id, sop.ReviewedHash!, sop.ReviewedPageVersion!.Value, "Jennifer"));
    }

    private async Task<(int, int, int)> CountsAsync()
        => (await _b.CountAsync("Pages"), await _b.CountAsync("PageVersions"), await _b.CountAsync("SopRecords"));

    /// <summary>Staff are still sent to the Word file, not the page.</summary>
    private async Task AssertWordIsOfficialAsync(int id)
    {
        Assert.Null(await _b.Lookup.ForSourceAsync((await SopAsync(id)).SourceCatalogId!.Value));
        Assert.Equal(0, await _b.CountAsync("SopOfficialVersions", $"SopId = {id}"));
    }

    private ReviewImportsViewModel ViewModel()
    {
        var identity = _b.Identity();
        return new(_b.ReviewImports, _b.MarkReviewed, _b.MarkSectionReviewed, _b.Flag, _b.NotSop, _b.PublishHeldBack, _b.Reimport, _b.Binder,
            new CurrentProfile(new AppUserService(_b.CatalogDb, identity), identity));
    }
}
