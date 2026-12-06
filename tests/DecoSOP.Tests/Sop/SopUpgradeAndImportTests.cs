using System.Security.Cryptography;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services.Online;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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
        await _b.SyncAsync(null);
        var catalogued = await _b.CatalogFileAsync("Dept/Sterilization.docx");
        await using (var db = _b.CatalogDb.CreateDbContext())   // as if the sync had not seen this one yet
            await db.SopFiles.Where(f => f.StoredFileName == "Dept/Not catalogued.docx").ExecuteDeleteAsync();

        var exit = await WordImporter.RunAsync(["import-online", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]);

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
        await _b.SyncAsync(null);
        await _b.ExecAsync("CREATE TRIGGER FailRegistration BEFORE INSERT ON SopRecords BEGIN SELECT RAISE(ABORT, 'forced'); END;");

        var first = await WordImporter.RunAsync(["import-online", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]);
        Assert.Equal(2, first);   // reported as failed
        Assert.Equal(0, await _b.CountAsync("Pages"));
        Assert.Equal(0, await _b.CountAsync("SopRecords"));

        await _b.ExecAsync("DROP TRIGGER FailRegistration;");
        Assert.Equal(0, await WordImporter.RunAsync(["import-online", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]));
        Assert.Equal(0, await WordImporter.RunAsync(["import-online", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]));

        Assert.Equal(1, await _b.CountAsync("Pages"));
        var sop = Assert.Single(await _b.Reader.GetByStatesAsync([SopState.Imported]));
        Assert.Equal(("Hand hygiene.docx", (await _b.CatalogFileAsync("Hand hygiene.docx")).Id), (sop.SourceRelativePath, sop.SourceCatalogId));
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
