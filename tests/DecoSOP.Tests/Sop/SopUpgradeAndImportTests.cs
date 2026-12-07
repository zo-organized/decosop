using System.Security.Cryptography;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services.Online;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Sop.Application;
using Sop.Application.Commands.AcceptImportedSop;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// Upgrading an EXISTING Binder database (not only a fresh one), by the app and by the importer,
/// and the importer's one-operation-per-file guarantee.
/// </summary>
public sealed class SopUpgradeAndImportTests : IDisposable
{
    private readonly SopBinder _b = new(upgrade: false);

    public void Dispose() => _b.Dispose();

    /// <summary>
    /// A Binder database as the released Online Binder left it: no SavedBy columns, no Sop
    /// tables — with a page, a history entry and a section in it.
    /// </summary>
    private async Task MakePrePilotDatabaseAsync()
    {
        await using (var db = _b.Online.CreateDbContext())
        {
            await db.Database.EnsureCreatedAsync();
            var section = new OnlineSection { Module = OnlineModule.Sop, Name = "Dept" };
            db.Sections.Add(section);
            await db.SaveChangesAsync();
            var page = new OnlinePage { Module = OnlineModule.Sop, SectionId = section.Id, Title = "Old page", Html = "<p>old v2</p>", Version = 2 };
            db.Pages.Add(page);
            await db.SaveChangesAsync();
            db.PageVersions.Add(new OnlinePageVersion { PageId = page.Id, Version = 1, Title = "Old page", Html = "<p>old v1</p>", SavedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        await _b.ExecAsync("ALTER TABLE Pages DROP COLUMN SavedBy; ALTER TABLE PageVersions DROP COLUMN SavedBy;");
        Assert.False(await HasColumnAsync("Pages", "SavedBy"));
        Assert.False(await TableExistsAsync("SopRecords"));
    }

    private async Task<bool> HasColumnAsync(string table, string column)
        => await ScalarAsync($"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}'") > 0;

    private async Task<bool> TableExistsAsync(string name)
        => await ScalarAsync($"SELECT COUNT(*) FROM sqlite_master WHERE name = '{name}'") > 0;

    private async Task<long> ScalarAsync(string sql)
    {
        await using var c = new SqliteConnection(_b.Cs);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private async Task AssertUpgradedAsync()
    {
        foreach (var (table, column, _) in BinderDatabase.AddedColumns) Assert.True(await HasColumnAsync(table, column));
        Assert.True(await TableExistsAsync("SopRecords"));
        Assert.True(await TableExistsAsync("SopOfficialVersions"));
        Assert.True(await TableExistsAsync("SopOfficialVersions_NoUpdate"));
        Assert.True(await TableExistsAsync("SopOfficialVersions_NoDelete"));

        // The old content is intact, and saves from before the upgrade show as "unknown" (null).
        await using var db = _b.Online.CreateDbContext();
        var page = await db.Pages.SingleAsync(p => p.Title == "Old page");
        Assert.Equal(("<p>old v2</p>", 2, null), (page.Html, page.Version, page.SavedBy));
        var version = await db.PageVersions.SingleAsync(v => v.PageId == page.Id);
        Assert.Equal(("<p>old v1</p>", null), (version.Html, version.SavedBy));
    }

    [Fact]
    public async Task TheAppUpgradeAddsSavedByAndSopTablesToAnExistingBinder_AndKeepsItsData()
    {
        await MakePrePilotDatabaseAsync();

        await BinderDatabase.UpgradeAsync(_b.OnlinePath);
        await BinderDatabase.UpgradeAsync(_b.OnlinePath);   // and running it again is harmless

        await AssertUpgradedAsync();
        // The upgraded database works end to end: a new SOP, saved by someone, officially versioned.
        var r = await _b.Create.HandleAsync(new global::Sop.Application.Commands.CreateBinderSop.CreateBinderSopCommand(null, "New", "<p>n</p>", "Pat"));
        Assert.True(r.Succeeded);
        Assert.Equal("Pat", (await _b.PageAsync(r.Page!.PageId)).SavedBy);
    }

    [Fact]
    public async Task TheImporterUpgradesAnExistingBinder_AndRecordsSourcePathCatalogIdAndHash()
    {
        await MakePrePilotDatabaseAsync();
        var dept = Path.Combine(_b.Root, "Dept");
        Directory.CreateDirectory(dept);
        var bytes = SopBinder.Docx("Sterilization", "Step one: gloves.");
        await File.WriteAllBytesAsync(Path.Combine(dept, "Sterilization.docx"), bytes);
        await File.WriteAllBytesAsync(Path.Combine(dept, "Not catalogued.docx"), SopBinder.Docx("Later"));
        await _b.SyncAsync();
        var catalogued = await _b.CatalogFileAsync("Dept/Sterilization.docx");
        await using (var db = _b.CatalogDb.CreateDbContext())   // as if the sync had not seen this one yet
            await db.SopFiles.Where(f => f.StoredFileName == "Dept/Not catalogued.docx").ExecuteDeleteAsync();

        var exit = await WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]);

        Assert.Equal(0, exit);
        await AssertUpgradedAsync();
        var records = await _b.Reader.GetByStatesAsync([SopState.Imported]);
        Assert.Equal(2, records.Count);
        var sop = records.Single(r => r.SourceRelativePath == "Dept/Sterilization.docx");
        Assert.Equal(catalogued.Id, sop.SourceCatalogId);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), sop.SourceHash);
        Assert.Equal(bytes.LongLength, sop.SourceSize);
        Assert.Equal(SourceProblem.None, sop.Exception);
        var page = await _b.PageAsync(sop.PageId);
        Assert.Equal((OnlineModule.Sop, "Sterilization"), (page.Module, page.Title));
        Assert.Contains("gloves", page.Html);

        var orphan = records.Single(r => r.SourceRelativePath == "Dept/Not catalogued.docx");
        Assert.Equal((null, SourceProblem.NotInCatalog), (orphan.SourceCatalogId, orphan.Exception));
    }

    [Fact]
    public async Task AFailedRegistrationLeavesNoPage_AndARerunImportsTheFileOnce()
    {
        await BinderDatabase.UpgradeAsync(_b.OnlinePath);
        await File.WriteAllBytesAsync(Path.Combine(_b.Root, "Hand hygiene.docx"), SopBinder.Docx("Wash"));
        await _b.SyncAsync();
        await _b.ExecAsync("CREATE TRIGGER FailRegistration BEFORE INSERT ON SopRecords BEGIN SELECT RAISE(ABORT, 'forced'); END;");

        var first = await WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]);
        Assert.Equal(2, first);   // reported as failed
        Assert.Equal(0, await _b.CountAsync("Pages"));
        Assert.Equal(0, await _b.CountAsync("SopRecords"));

        await _b.ExecAsync("DROP TRIGGER FailRegistration;");
        Assert.Equal(0, await WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]));
        Assert.Equal(0, await WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]));

        Assert.Equal(1, await _b.CountAsync("Pages"));
        var sop = Assert.Single(await _b.Reader.GetByStatesAsync([SopState.Imported]));
        Assert.Equal(("Hand hygiene.docx", (await _b.CatalogFileAsync("Hand hygiene.docx")).Id), (sop.SourceRelativePath, sop.SourceCatalogId));
    }

    private Task<int> ImportAsync()
        => WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]);

    [Fact]
    public async Task TwoWordFilesWithTheSameTitle_BothImport()
    {
        var dept = Path.Combine(_b.Root, "Dept");
        Directory.CreateDirectory(dept);
        await File.WriteAllBytesAsync(Path.Combine(dept, "Opening.docx"), SopBinder.Docx("Open the docx way"));
        await File.WriteAllBytesAsync(Path.Combine(dept, "Opening.docm"), SopBinder.Docx("Open the docm way"));
        await _b.SyncAsync();

        Assert.Equal(0, await ImportAsync());

        Assert.Equal(2, await _b.CountAsync("Pages", "Title = 'Opening'"));
        var records = await _b.Reader.GetByStatesAsync([SopState.Imported]);
        Assert.Equal(["Dept/Opening.docm", "Dept/Opening.docx"], records.Select(r => r.SourceRelativePath).Order());
    }

    [Fact]
    public async Task RerunningAnUnchangedSource_CreatesNoDuplicate()
    {
        await File.WriteAllBytesAsync(Path.Combine(_b.Root, "Hand hygiene.docx"), SopBinder.Docx("Wash"));
        await _b.SyncAsync();
        Assert.Equal(0, await ImportAsync());
        var before = Assert.Single(await _b.Reader.GetByStatesAsync([SopState.Imported]));

        Assert.Equal(0, await ImportAsync());

        Assert.Equal(1, await _b.CountAsync("Pages"));
        var after = Assert.Single(await _b.Reader.GetByStatesAsync([SopState.Imported]));
        Assert.Equal((before.SopId, SourceProblem.None), (after.SopId, after.Exception));
    }

    [Fact]
    public async Task RerunningAChangedSource_NeverOverwrites_ImportedIsFlaggedForReview_OfficialStaysOfficial()
    {
        var waitingFile = Path.Combine(_b.Root, "Waiting.docx");
        var officialFile = Path.Combine(_b.Root, "Accepted.docx");
        await File.WriteAllBytesAsync(waitingFile, SopBinder.Docx("waiting v1"));
        await File.WriteAllBytesAsync(officialFile, SopBinder.Docx("accepted v1"));
        await _b.SyncAsync();
        Assert.Equal(0, await ImportAsync());
        var records = await _b.Reader.GetByStatesAsync([SopState.Imported]);
        var waiting = records.Single(r => r.SourceRelativePath == "Waiting.docx");
        var official = records.Single(r => r.SourceRelativePath == "Accepted.docx");
        var accepted = await _b.Accept.HandleAsync(new AcceptImportedSopCommand(official.SopId, "Pat"));
        Assert.True(accepted.Succeeded, $"{accepted.Outcome} {accepted.Problem} {accepted.Message}");

        // Both Word files are edited, then the importer runs again.
        await File.WriteAllBytesAsync(waitingFile, SopBinder.Docx("waiting v2"));
        await File.WriteAllBytesAsync(officialFile, SopBinder.Docx("accepted v2"));
        Assert.Equal(0, await ImportAsync());

        Assert.Equal(2, await _b.CountAsync("Pages"));
        Assert.Contains("waiting v1", (await _b.PageAsync(waiting.PageId)).Html);
        Assert.Contains("accepted v1", (await _b.PageAsync(official.PageId)).Html);

        var flagged = (await _b.Reader.GetByIdAsync(waiting.SopId))!;
        Assert.Equal((SopState.Flagged, SourceProblem.Changed), (flagged.State, flagged.Exception));
        var review = await _b.ReviewImports.HandleAsync(new());
        Assert.Contains(review, r => r.SopId == waiting.SopId);

        var kept = (await _b.Reader.GetByIdAsync(official.SopId))!;
        Assert.Equal((SopState.Official, SourceProblem.Changed), (kept.State, kept.Exception));
        Assert.Single(await _b.Reader.GetOfficialVersionsAsync(official.SopId));   // no new official version
    }

    /// <summary>The SOP root with two departments, synced into the catalog.</summary>
    private async Task<(string Surgery, string Front)> TwoDepartmentsAsync()
    {
        var surgery = Path.Combine(_b.Root, "Surgery");
        var front = Path.Combine(_b.Root, "Front desk");
        Directory.CreateDirectory(Path.Combine(surgery, "Instruments"));
        Directory.CreateDirectory(front);
        await File.WriteAllBytesAsync(Path.Combine(surgery, "Sterilization.docx"), SopBinder.Docx("gloves"));
        await File.WriteAllBytesAsync(Path.Combine(surgery, "Instruments", "Packs.docx"), SopBinder.Docx("packs"));
        await File.WriteAllBytesAsync(Path.Combine(front, "Check-in.docx"), SopBinder.Docx("greet"));
        await _b.SyncAsync();
        return (surgery, front);
    }

    private Task<int> ImportFolderAsync(string folder, params string[] more)
        => WordImporter.RunAsync(["import-online", folder, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath, .. more]);

    private async Task<string> SectionPathAsync(int pageId)
    {
        await using var db = _b.Online.CreateDbContext();
        var names = new List<string>();
        var sectionId = (await db.Pages.SingleAsync(p => p.Id == pageId)).SectionId;
        while (sectionId is int id)
        {
            var s = await db.Sections.SingleAsync(x => x.Id == id);
            names.Insert(0, s.Name);
            sectionId = s.ParentId;
        }
        return string.Join("/", names);
    }

    [Fact]
    public async Task ADepartmentImport_StoresCatalogPaths_AndKeepsTheDepartmentFolder()
    {
        var (surgery, _) = await TwoDepartmentsAsync();

        Assert.Equal(0, await ImportFolderAsync(surgery, "--sop-root", _b.Root));

        var records = await _b.Reader.GetByStatesAsync([SopState.Imported]);
        Assert.Equal(["Surgery/Instruments/Packs.docx", "Surgery/Sterilization.docx"], records.Select(r => r.SourceRelativePath).Order());
        foreach (var r in records)
        {
            Assert.Equal((await _b.CatalogFileAsync(r.SourceRelativePath!)).Id, r.SourceCatalogId);
            Assert.Equal(SourceProblem.None, r.Exception);
        }
        var sterilization = records.Single(r => r.SourceRelativePath == "Surgery/Sterilization.docx");
        var packs = records.Single(r => r.SourceRelativePath == "Surgery/Instruments/Packs.docx");
        Assert.Equal("Surgery", await SectionPathAsync(sterilization.PageId));
        Assert.Equal("Surgery/Instruments", await SectionPathAsync(packs.PageId));
    }

    [Fact]
    public async Task ImportingFromTheSopRootAfterADepartment_CreatesNoDuplicates()
    {
        var (surgery, _) = await TwoDepartmentsAsync();
        Assert.Equal(0, await ImportFolderAsync(surgery, "--sop-root", _b.Root));
        var before = await _b.Reader.GetByStatesAsync([SopState.Imported]);

        Assert.Equal(0, await ImportFolderAsync(_b.Root, "--sop-root", _b.Root));

        Assert.Equal(3, await _b.CountAsync("Pages"));
        Assert.Equal(1, await _b.CountAsync("Sections", "Name = 'Surgery'"));
        var after = await _b.Reader.GetByStatesAsync([SopState.Imported]);
        Assert.Equal(3, after.Count);
        foreach (var b in before)
            Assert.Equal((b.SopId, b.PageId), after.Where(a => a.SourceRelativePath == b.SourceRelativePath).Select(a => (a.SopId, a.PageId)).Single());
        Assert.Equal("Front desk", await SectionPathAsync(after.Single(a => a.SourceRelativePath == "Front desk/Check-in.docx").PageId));
    }

    [Fact]
    public async Task AFolderOutsideTheSopRoot_IsRefused()
    {
        await TwoDepartmentsAsync();
        await BinderDatabase.UpgradeAsync(_b.OnlinePath);
        var outside = Path.Combine(Path.GetDirectoryName(_b.Root)!, "Elsewhere");
        Directory.CreateDirectory(outside);
        await File.WriteAllBytesAsync(Path.Combine(outside, "Stray.docx"), SopBinder.Docx("stray"));

        Assert.Equal(1, await ImportFolderAsync(outside, "--sop-root", _b.Root));

        Assert.Equal(0, await _b.CountAsync("Pages"));
        Assert.Equal(0, await _b.CountAsync("SopRecords"));
    }

    [Fact]
    public async Task AnSopImportThatMatchesNoCatalogFile_IsRefused()
    {
        // A department given itself as the SOP root: its paths leave out the department, so
        // nothing matches the catalog, and nothing may be written.
        var (surgery, _) = await TwoDepartmentsAsync();
        await BinderDatabase.UpgradeAsync(_b.OnlinePath);

        Assert.Equal(1, await ImportFolderAsync(surgery, "--sop-root", surgery));

        Assert.Equal(0, await _b.CountAsync("Pages"));
        Assert.Equal(0, await _b.CountAsync("Sections"));
        Assert.Equal(0, await _b.CountAsync("SopRecords"));
    }

    [Fact]
    public async Task AnSopImportWithoutSopRoot_IsRefused_EvenWhenAFileNameMatchesARootFile()
    {
        // Surgery/Checklist.docx would be stored as "Checklist.docx" and pick up the root
        // file's catalog entry, so the catalog check alone would pass.
        var (surgery, _) = await TwoDepartmentsAsync();
        await File.WriteAllBytesAsync(Path.Combine(_b.Root, "Checklist.docx"), SopBinder.Docx("root list"));
        await File.WriteAllBytesAsync(Path.Combine(surgery, "Checklist.docx"), SopBinder.Docx("surgery list"));
        await _b.SyncAsync();

        Assert.Equal(1, await ImportFolderAsync(surgery));

        Assert.False(File.Exists(_b.OnlinePath));   // not even created or upgraded
    }

    [Fact]
    public async Task AnSopImportOfAFolderWithNoWordFiles_IsRefused_AndCreatesNoDatabase()
    {
        await TwoDepartmentsAsync();
        var empty = Path.Combine(_b.Root, "Empty dept");
        Directory.CreateDirectory(empty);
        await File.WriteAllTextAsync(Path.Combine(empty, "notes.txt"), "not a Word file");

        Assert.NotEqual(0, await ImportFolderAsync(empty, "--sop-root", _b.Root));

        Assert.False(File.Exists(_b.OnlinePath));
    }

    [Fact]
    public async Task ADocsImportCreatesNoSopRecords()
    {
        await File.WriteAllBytesAsync(Path.Combine(_b.Root, "Memo.docx"), SopBinder.Docx("Memo"));
        Assert.Equal(0, await WordImporter.RunAsync(["import-online", _b.Root, "--module", "doc", "--db", _b.OnlinePath]));
        Assert.Equal(1, await _b.CountAsync("Pages", "Module = 'doc'"));
        Assert.Equal(0, await _b.CountAsync("SopRecords"));
    }
}
