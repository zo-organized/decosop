using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using DecoSOP.Services.Search;
using DecoSOP.Services.Users;
using Library.Application.Abstractions;
using Library.Application.Queries.GetFileReading;
using Library.Application.Queries.GetSectionContents;
using Library.Domain;
using Sop.Application;
using Sop.Application.Commands.PublishReviewedSops;
using Sop.Application.Commands.SaveSopPage;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// The migration from start to go-live on scratch data (spec §6.1, D17, Appendix A item 4): real
/// Word files, the real folder sync, the real importer, the real Sop commands and the real Library
/// queries, on SQLite in a temporary folder. It proves three things:
/// <list type="number">
/// <item>marking an SOP Reviewed leaves the Word file official: staff still read the Word file from every way in;</item>
/// <item>a change to the Word file or to the reviewed page cancels the review;</item>
/// <item>Publish makes exactly the reviewed page official (version 1 = the reviewed page version), with no re-import.</item>
/// </list>
/// </summary>
public sealed class GoLiveEndToEndTests : IDisposable
{
    private const string SterilizationPath = "Surgery/Sterilization.docx";
    private static readonly SectionPath Surgery = SectionPath.Of("Surgery");
    private readonly SopBinder _b = new();

    public void Dispose() => _b.Dispose();

    private string Full(string rel) => Path.Combine(_b.Root, rel.Replace('/', Path.DirectorySeparatorChar));

    private async Task WriteWordAsync(string rel, params string[] paragraphs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(rel))!);
        await File.WriteAllBytesAsync(Full(rel), SopBinder.Docx(paragraphs));
    }

    private Task<int> RunImporterAsync()
        => WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]);

    private async Task<SopRecord> SopAsync() => (await _b.Reader.GetBySourcePathAsync(SterilizationPath))!;

    [Fact]
    public async Task ReviewKeepsWordOfficial_AChangeCancelsTheReview_PublishMakesTheReviewedPageVersionOne()
    {
        await WriteWordAsync(SterilizationPath, "Sterilization steps", "Wear gloves");
        await WriteWordAsync("Surgery/Hand hygiene.docx", "Wash");
        await _b.SyncAsync();
        Assert.Equal(0, await RunImporterAsync());
        var fileId = (await _b.CatalogFileAsync(SterilizationPath)).Id;
        var sop = await SopAsync();
        var pageId = sop.PageId;
        var wordHref = $"/sops/{fileId}";
        var pageHref = OfficialCopyLookup.PageHref(pageId);
        Assert.Equal(SopState.Imported, sop.State);
        Assert.Equal(2, await _b.CountAsync("Pages"));

        // ---- 1. Reviewed: the Word file stays official everywhere ----
        Assert.Equal(SopOutcome.Ok, (await _b.ReviewAsync(sop.SopId, "Rev")).Outcome);
        sop = await SopAsync();
        Assert.Equal((SopState.Reviewed, "Rev"), (sop.State, sop.ReviewedBy));
        Assert.Empty(await _b.Reader.GetOfficialVersionsAsync(sop.SopId));
        await AssertStaffReadTheWordFileAsync(fileId, pageId, wordHref);

        // ---- 2a. Editing the reviewed page cancels the review ----
        var page = await _b.PageAsync(pageId);
        var save = await _b.Save.HandleAsync(new SaveSopPageCommand(pageId, page.SectionId, page.Title, page.Html + "<p>Tidied</p>", page.Version, false, "Rev"));
        Assert.Equal(SopOutcome.Ok, save.Outcome);
        sop = await SopAsync();
        Assert.Equal(SopState.Flagged, sop.State);
        Assert.Null(sop.ReviewedHash);
        Assert.Null(sop.ReviewedPageVersion);
        await AssertStaffReadTheWordFileAsync(fileId, pageId, wordHref);

        // ---- 2b. A Word change after the review stops go-live, and the importer converts it again ----
        Assert.Equal(SopOutcome.Ok, (await _b.ReviewAsync(sop.SopId, "Rev")).Outcome);
        await WriteWordAsync(SterilizationPath, "Sterilization steps", "Wear gloves", "New: check the indicator strip");

        var refused = await _b.GoLiveAsync(sop.SopId);
        Assert.Equal(PublishOutcome.ReadinessChanged, refused.Outcome);
        Assert.Contains(refused.Problems, p => p.SopId == sop.SopId);
        Assert.Equal((SopState.Reviewed, 0), ((await SopAsync()).State, await _b.CountAsync("SopOfficialVersions")));
        Assert.Equal(0, await _b.CountAsync("SopMigrationClosure"));

        Assert.Equal(0, await RunImporterAsync());
        sop = await SopAsync();
        Assert.Equal((SopState.Flagged, SopRecord.ReconvertedReason), (sop.State, sop.FlagReason));
        Assert.Null(sop.ReviewedHash);
        Assert.Contains("indicator strip", (await _b.PageAsync(pageId)).Html);   // the same page, a new version
        Assert.Equal(2, await _b.CountAsync("Pages"));
        await AssertStaffReadTheWordFileAsync(fileId, pageId, wordHref);

        // ---- 3. Publish: exactly the reviewed page becomes version 1, without importing again ----
        Assert.Equal(SopOutcome.Ok, (await _b.ReviewAsync(sop.SopId, "Rev")).Outcome);
        sop = await SopAsync();
        var reviewedPage = await _b.PageAsync(pageId);
        Assert.Equal(reviewedPage.Version, sop.ReviewedPageVersion);
        var pageVersionsBefore = await _b.CountAsync("PageVersions");

        var published = await _b.GoLiveAsync(sop.SopId);   // Hand hygiene is held back by name
        Assert.Equal(PublishOutcome.Published, published.Outcome);

        sop = await SopAsync();
        Assert.Equal(SopState.Official, sop.State);
        var v1 = Assert.Single(await _b.Reader.GetOfficialVersionsAsync(sop.SopId));
        Assert.Equal((1, OfficialVersionReason.Accepted, "Jennifer"), (v1.Number, v1.Reason, v1.MadeOfficialBy));
        Assert.Equal(sop.ReviewedPageVersion, v1.PageVersion);
        Assert.Equal((reviewedPage.Title, reviewedPage.Html), (v1.Title, v1.Html));
        Assert.Equal(v1.OfficialVersionId, sop.OfficialVersionId);

        // No re-import: the page itself is untouched, and the importer is now closed for SOPs.
        var after = await _b.PageAsync(pageId);
        Assert.Equal((reviewedPage.Version, reviewedPage.Html), (after.Version, after.Html));
        Assert.Equal(pageVersionsBefore, await _b.CountAsync("PageVersions"));
        Assert.Equal(1, await RunImporterAsync());
        Assert.Equal(2, await _b.CountAsync("Pages"));
        Assert.Equal(1, await _b.CountAsync("SopOfficialVersions"));

        // Staff are now sent to the page; the held-back SOP still reads as its Word file.
        var row = (await Contents()).Items.Single(i => i.Title == "Sterilization");
        Assert.Equal((LibraryItemType.OfficialSop, pageHref), (row.Type, _b.Links.Href(row.Destination)));
        Assert.Equal(pageId, (await _b.Lookup.ForSourceAsync(fileId))!.PageId);
        var held = (await Contents()).Items.Single(i => i.Title == "Hand hygiene");
        Assert.Equal(LibraryItemType.SopAwaitingReview, held.Type);
        var heldSop = (await _b.Reader.GetBySourcePathAsync("Surgery/Hand hygiene.docx"))!;
        Assert.Equal(MigrationOutcome.HeldBack, (await _b.Reader.GetMigrationMembersAsync()).Single(m => m.SopId == heldSop.SopId).Outcome);
    }

    [Fact]
    public async Task NotAnSop_RemovesTheWorkingCopy_AndTheFormReadsAsAnOrdinaryWordFileEverywhere()
    {
        const string formPath = "Surgery/Sign-in form.docx";
        await WriteWordAsync(formPath, "Name", "Date");
        await _b.SyncAsync();
        Assert.Equal(0, await RunImporterAsync());
        var fileId = (await _b.CatalogFileAsync(formPath)).Id;
        var sop = (await _b.Reader.GetBySourcePathAsync(formPath))!;
        var page = await _b.PageAsync(sop.PageId);

        var r = await _b.NotSop.HandleAsync(new global::Sop.Application.Commands.MarkNotSop.MarkNotSopCommand(sop.SopId, page.Version, "Rev"));

        Assert.True(r.Succeeded, r.Message);
        Assert.Equal(SopState.NotSop, (await _b.Reader.GetByIdAsync(sop.SopId))!.State);
        Assert.Equal(0, await _b.CountAsync("Pages", "DeletedAt IS NULL"));
        var row = (await Contents()).Items.Single(i => i.Title == "Sign-in form");
        Assert.Equal((LibraryItemType.WordFile, $"/sops/{fileId}"), (row.Type, _b.Links.Href(row.Destination)));
        var links = await _b.HitLinks.ForAsync([new SearchHit(SearchDb.ModuleOnlineSop, sop.PageId, "", "", "", "", "", 0)]);
        Assert.All(links.Values, href => Assert.Equal($"/sops/{fileId}", href));   // an old link to the page opens the form

        Assert.Equal(0, await RunImporterAsync());   // re-running the importer leaves it alone
        Assert.Equal(SopState.NotSop, (await _b.Reader.GetByIdAsync(sop.SopId))!.State);
        Assert.Equal(0, await _b.CountAsync("Pages", "DeletedAt IS NULL"));
    }

    private Task<SectionContents> Contents()
        => _b.SectionContents.HandleAsync(new GetSectionContentsQuery(new SectionKey(LibraryArea.Sops, Surgery)));

    /// <summary>Browsing, the reading pane, search, Favorites, To Review, an old page link and the sidebar all lead to the Word file.</summary>
    private async Task AssertStaffReadTheWordFileAsync(int fileId, int pageId, string wordHref)
    {
        // Browsing: one row, the Word file, read.
        var rows = (await Contents()).Items.Where(i => i.Title == "Sterilization").ToList();
        var row = Assert.Single(rows);
        Assert.Equal(LibraryItemType.SopAwaitingReview, row.Type);
        Assert.Equal(wordHref, _b.Links.Href(row.Destination));

        // The reading pane: the Word file's preview, not the working copy.
        var reading = await new GetFileReadingQueryHandler(_b.LibraryCatalog, _b.Standings, new Previews())
            .HandleAsync(new GetFileReadingQuery(LibraryArea.Sops, fileId));
        Assert.NotNull(reading);
        Assert.Equal(LibraryItemType.SopAwaitingReview, reading!.Item.Type);

        // /sops/{id} shows the Word file, with no "now lives in the Binder" redirect.
        Assert.Null(await _b.Lookup.ForSourceAsync(fileId));

        // Search: both the Word file and the working copy's page lead to the Word file.
        var links = await _b.HitLinks.ForAsync([
            new SearchHit(SearchDb.ModuleSop, fileId, "", "", "", "", "", 0),
            new SearchHit(SearchDb.ModuleOnlineSop, pageId, "", "", "", "", "", 0)]);
        Assert.All(links.Values, href => Assert.Equal(wordHref, href));

        // Favorites and To Review: an entry for the file or for the page opens the Word file.
        var lists = _b.Lists(_b.Identity());
        await lists.GetListsAsync();
        foreach (var key in new[] { UserListService.FavoritesKey, UserListService.ReviewKey })
        {
            foreach (var (entity, id) in new[] { (ListEntity.SopFile, fileId), (ListEntity.OnlinePage, pageId) })
                if (!(await lists.GetMembershipAsync(entity, id)).Contains(key)) await lists.ToggleAsync(key, entity, id);
            Assert.All(await lists.GetItemsAsync(key), e => Assert.Equal(wordHref, e.Href));
        }

        // The Binder sidebar never shows the working copy.
        var tree = await _b.Lookup.WithoutWorkingCopiesAsync(await _b.Binder.GetTreeAsync(OnlineModule.Sop));
        Assert.Equal(0, tree.TotalPages);
    }

    private sealed class Previews : IFilePreviews
    {
        public bool ConverterAvailable => true;
        public Task<bool> SourceExistsAsync(LibraryArea area, string relativePath, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> ConvertAsync(LibraryArea area, CatalogFile file, CancellationToken ct = default) => Task.FromResult(true);
    }
}
