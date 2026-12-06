using System.Security.Cryptography;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services.Online;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Sop.Application;
using Sop.Application.Commands.AcceptImportedSop;
using Sop.Application.Commands.CreateBinderSop;
using Sop.Application.Commands.FlagImportedSop;
using Sop.Application.Commands.RestoreSopVersion;
using Sop.Application.Commands.SaveSopPage;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>The §6.3 acceptance tests and the SOP write rules, on real SQLite in a temp folder.</summary>
public sealed class SopBinderTests : IDisposable
{
    private readonly SopBinder _b = new();

    public void Dispose() => _b.Dispose();

    private Task<SopResult> SaveAsync(int pageId, string html, int expectedVersion, bool overwrite = false, string by = "Sam")
        => _b.Save.HandleAsync(new SaveSopPageCommand(pageId, null, "Sterilization", html, expectedVersion, overwrite, by));

    private async Task<List<OfficialVersion>> OfficialVersionsAsync(int sopId)
        => (await _b.Reader.GetOfficialVersionsAsync(sopId)).OrderBy(v => v.Number).ToList();

    // ---------- §6.3 acceptance tests ----------

    [Fact]
    public async Task AcceptThenFiftyOneSaves_EveryOfficialVersionStillOpensUnchanged()
    {
        var (pageId, sopId) = await _b.OfficialAsync(html: "<p>accepted</p>");
        for (var i = 1; i <= 51; i++)
        {
            var r = await SaveAsync(pageId, $"<p>edit {i}</p>", expectedVersion: i);
            Assert.Equal(SopOutcome.Ok, r.Outcome);
        }

        var versions = await OfficialVersionsAsync(sopId);
        Assert.Equal(52, versions.Count);
        Assert.Equal(Enumerable.Range(1, 52), versions.Select(v => v.Number));
        Assert.Equal((OfficialVersionReason.Accepted, "<p>accepted</p>", 1), (versions[0].Reason, versions[0].Html, versions[0].PageVersion));
        for (var i = 1; i <= 51; i++)
        {
            var v = await _b.Reader.GetOfficialVersionAsync(versions[i].OfficialVersionId);
            Assert.Equal($"<p>edit {i}</p>", v!.Html);
            Assert.Equal(i + 1, v.PageVersion);
        }

        // The ordinary history was pruned to 50; the official versions were not touched.
        Assert.Equal(OnlinePageWrites.MaxVersionsPerPage, await _b.CountAsync("PageVersions", $"PageId = {pageId}"));
        Assert.Equal(52, await _b.CountAsync("SopOfficialVersions"));
        var sop = await _b.Reader.GetByIdAsync(sopId);
        Assert.Equal(versions[^1].OfficialVersionId, sop!.OfficialVersionId);
    }

    [Fact]
    public async Task TwoEditorsSaveTheSameVersionAtOnce_OneWinsTheOtherGetsAConflict_SaveAnywayIsAlsoOfficial()
    {
        var (pageId, sopId) = await _b.OfficialAsync();
        var expected = 1;
        for (var round = 0; round < 5; round++)
        {
            using var start = new Barrier(2);
            Task<SopResult> Editor(string name) => Task.Run(() =>
            {
                start.SignalAndWait();
                return SaveAsync(pageId, $"<p>{name} {round}</p>", expected, by: name);
            });
            var results = await Task.WhenAll(Editor("A"), Editor("B"));

            Assert.Single(results, r => r.Outcome == SopOutcome.Ok);
            var conflict = Assert.Single(results, r => r.Outcome == SopOutcome.Conflict);   // a real conflict, not "database is busy"
            Assert.NotNull(conflict.Page);
            var loser = results[0].Outcome == SopOutcome.Conflict ? "A" : "B";
            Assert.Equal(expected + 1, conflict.Page!.Version);   // the winner's version, shown to the loser

            // The loser keeps their draft and chooses "save anyway".
            var anyway = await SaveAsync(pageId, $"<p>{loser} {round}</p>", expected, overwrite: true, by: loser);
            Assert.Equal(SopOutcome.Ok, anyway.Outcome);
            expected += 2;
        }

        var versions = await OfficialVersionsAsync(sopId);
        Assert.Equal(1 + 10, versions.Count);   // accepted + both saves of every round
        for (var round = 0; round < 5; round++)
        {
            Assert.Contains(versions, v => v.Html == $"<p>A {round}</p>" && v.SavedBy == "A");
            Assert.Contains(versions, v => v.Html == $"<p>B {round}</p>" && v.SavedBy == "B");
        }
    }

    [Fact]
    public async Task RestoringAnOldVersionProducesANewOfficialVersion()
    {
        var (pageId, sopId) = await _b.OfficialAsync(html: "<p>original</p>");
        await SaveAsync(pageId, "<p>bad edit</p>", 1);
        int versionId;
        await using (var db = _b.Online.CreateDbContext())
            versionId = (await db.PageVersions.SingleAsync(v => v.PageId == pageId && v.Version == 1)).Id;

        var r = await _b.Restore.HandleAsync(new RestoreSopVersionCommand(pageId, versionId, "Pat"));

        Assert.Equal(SopOutcome.Ok, r.Outcome);
        Assert.Equal("<p>original</p>", (await _b.PageAsync(pageId)).Html);
        var last = (await OfficialVersionsAsync(sopId))[^1];
        Assert.Equal((3, OfficialVersionReason.Restored, "<p>original</p>", "Pat"), (last.Number, last.Reason, last.Html, last.SavedBy));
    }

    [Fact]
    public async Task AFailedOfficialVersionWrite_LeavesThePreviousOfficialContentAndNoPartialVersion()
    {
        var (pageId, sopId) = await _b.OfficialAsync(html: "<p>official</p>");
        var pageVersionsBefore = await _b.CountAsync("PageVersions");
        var notificationsBefore = _b.Notify.Count;
        // A real SQLite failure inside the official-version insert, not a fake.
        await _b.ExecAsync("""
            CREATE TRIGGER ForceFailure BEFORE INSERT ON SopOfficialVersions
            BEGIN SELECT RAISE(ABORT, 'disk said no'); END;
            """);

        var ex = await Record.ExceptionAsync(() => SaveAsync(pageId, "<p>lost edit</p>", 1));
        Assert.NotNull(ex);

        var page = await _b.PageAsync(pageId);
        Assert.Equal(("<p>official</p>", 1), (page.Html, page.Version));
        Assert.Equal(pageVersionsBefore, await _b.CountAsync("PageVersions"));
        Assert.Equal(1, await _b.CountAsync("SopOfficialVersions"));
        var sop = await _b.Reader.GetByIdAsync(sopId);
        Assert.Equal((await OfficialVersionsAsync(sopId)).Single().OfficialVersionId, sop!.OfficialVersionId);
        Assert.Equal(notificationsBefore, _b.Notify.Count);   // nothing committed, nobody told

        await _b.ExecAsync("DROP TRIGGER ForceFailure;");
        Assert.Equal(SopOutcome.Ok, (await SaveAsync(pageId, "<p>retried</p>", 1)).Outcome);
    }

    // ---------- official versions are permanent ----------

    [Fact]
    public async Task OfficialVersionsCannotBeChangedOrDeletedInTheDatabase()
    {
        await _b.OfficialAsync();
        await Assert.ThrowsAsync<SqliteException>(() => _b.ExecAsync("UPDATE SopOfficialVersions SET Html = 'tampered';"));
        await Assert.ThrowsAsync<SqliteException>(() => _b.ExecAsync("DELETE FROM SopOfficialVersions;"));
        Assert.Equal(1, await _b.CountAsync("SopOfficialVersions", "Html = '<p>v1</p>'"));
    }

    // ---------- every write goes through a Sop operation ----------

    [Fact]
    public async Task TheBindersDirectWritesRefuseSopPages()
    {
        var (pageId, _) = await _b.OfficialAsync();
        var binder = _b.Binder;
        await Assert.ThrowsAsync<InvalidOperationException>(() => binder.SavePageAsync(pageId, null, "T", "<p>x</p>", 1, overwrite: true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => binder.DeletePageAsync(pageId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => binder.CreatePageAsync(OnlineModule.Sop, null, "T", "<p>x</p>"));
        Assert.Equal("<p>v1</p>", (await _b.PageAsync(pageId)).Html);
        Assert.Null((await _b.PageAsync(pageId)).DeletedAt);
    }

    [Fact]
    public async Task TheScreensWriterRoutesByTheStoredPage_NotTheUrl()
    {
        var writer = _b.Writer();
        var (official, sopId) = await _b.OfficialAsync();
        var imported = (await _b.ImportAsync("Waiting", catalogId: 2)).Page!.PageId;

        // An imported SOP cannot be changed from the editor, whichever route a screen came from.
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => writer.SaveAsync(imported, null, "Waiting", "<p>x</p>", 1, overwrite: true));
        Assert.Equal(SopMessages.WaitingForReview, refused.Message);
        Assert.Equal("<p>Imported</p>", (await _b.PageAsync(imported)).Html);

        // An official SOP saved through the writer leaves its official version, saved by the PC profile.
        var saved = await writer.SaveAsync(official, null, "Sterilization", "<p>v2</p>", 1, overwrite: false);
        Assert.Equal(OnlineSaveStatus.Saved, saved.Status);
        var v = (await OfficialVersionsAsync(sopId))[^1];
        Assert.Equal(("<p>v2</p>", $"PC {SopBinder.MachineIp}"), (v.Html, v.SavedBy));
        Assert.Equal($"PC {SopBinder.MachineIp}", (await _b.PageAsync(official)).SavedBy);

        // Delete on an SOP page retires it and keeps its official versions.
        await writer.DeleteAsync(official);
        Assert.NotNull((await _b.PageAsync(official)).DeletedAt);
        Assert.Equal(SopState.Retired, (await _b.Reader.GetByIdAsync(sopId))!.State);
        Assert.Equal(2, (await OfficialVersionsAsync(sopId)).Count);

        // A Docs page still goes the Binder's own way, and records who saved it.
        var doc = await writer.CreateAsync(OnlineModule.Doc, null, "Staff memo", "<p>m</p>");
        Assert.Equal(OnlineSaveStatus.Saved, (await writer.SaveAsync(doc.Id, null, "Staff memo", "<p>m2</p>", 1, false)).Status);
        Assert.Empty(await _b.Reader.GetByPageIdsAsync([doc.Id]));
        await using var db = _b.Online.CreateDbContext();
        Assert.Equal($"PC {SopBinder.MachineIp}", (await db.PageVersions.SingleAsync(x => x.PageId == doc.Id)).SavedBy);
    }

    [Fact]
    public async Task AFlaggedWorkingCopyIsSavedWithoutAnOfficialVersion()
    {
        var imported = await _b.ImportAsync("Needs fixing");
        await _b.Flag.HandleAsync(new FlagImportedSopCommand(imported.SopId!.Value, "Rev"));
        var r = await _b.Writer().SaveAsync(imported.Page!.PageId, null, "Needs fixing", "<p>fixed</p>", 1, false);
        Assert.Equal(OnlineSaveStatus.Saved, r.Status);
        Assert.Equal(0, await _b.CountAsync("SopOfficialVersions"));
    }

    [Fact]
    public async Task APrePilotPageIsReadableButCannotBeEdited_AndCanBeRetired()
    {
        int pageId;
        await using (var db = _b.Online.CreateDbContext())
        {
            var page = new OnlinePage { Module = OnlineModule.Sop, Title = "Trial", Html = "<p>trial</p>" };
            db.Pages.Add(page);
            await db.SaveChangesAsync();
            pageId = page.Id;
        }
        var writer = _b.Writer();

        var save = await Assert.ThrowsAsync<InvalidOperationException>(() => writer.SaveAsync(pageId, null, "Trial", "<p>edit</p>", 1, true));
        Assert.Equal(SopMessages.PrePilot, save.Message);
        Assert.Equal("<p>trial</p>", (await _b.PageAsync(pageId)).Html);
        Assert.Empty(await _b.Reader.GetByPageIdsAsync([pageId]));   // never silently made official

        await writer.DeleteAsync(pageId);
        var sop = Assert.Single(await _b.Reader.GetByPageIdsAsync([pageId]));
        Assert.Equal((SopOrigin.PrePilot, SopState.Retired), (sop.Origin, sop.State));
        Assert.NotNull((await _b.PageAsync(pageId)).DeletedAt);
    }

    [Fact]
    public async Task ABinderOnlySopIsOfficialFromItsFirstSave()
    {
        var r = await _b.Create.HandleAsync(new CreateBinderSopCommand(null, "Written here", "<p>new</p>", "Pat"));
        var sop = await _b.Reader.GetByIdAsync(r.SopId!.Value);
        Assert.Equal((SopOrigin.BinderOnly, SopState.Official, null), (sop!.Origin, sop.State, sop.SourceRelativePath));
        var v = Assert.Single(await OfficialVersionsAsync(sop.SopId));
        Assert.Equal((1, OfficialVersionReason.Created, "<p>new</p>"), (v.Number, v.Reason, v.Html));
    }

    // ---------- acceptance against real files ----------

    [Fact]
    public async Task TheHashDecides_AModifiedTimeChangeAloneDoesNotBlock_ChangedAndMissingOriginalsDo()
    {
        var bytes = SopBinder.Docx("Step one");
        Directory.CreateDirectory(Path.Combine(_b.Root, "Dept"));
        string Full(string name) => Path.Combine(_b.Root, "Dept", name);
        foreach (var name in new[] { "Touched.docx", "Edited.docx", "Gone.docx" }) await File.WriteAllBytesAsync(Full(name), bytes);
        await _b.SyncAsync(null);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));

        async Task<SopResult> AcceptAsync(string name)
        {
            var file = await _b.CatalogFileAsync($"Dept/{name}");
            var imported = await _b.ImportAsync(name, catalogId: file.Id, hash: hash);
            return await _b.Accept.HandleAsync(new AcceptImportedSopCommand(imported.SopId!.Value, "Pat"));
        }

        File.SetLastWriteTimeUtc(Full("Touched.docx"), DateTime.UtcNow.AddDays(3));
        await File.WriteAllBytesAsync(Full("Edited.docx"), SopBinder.Docx("Step one, changed"));
        File.Delete(Full("Gone.docx"));   // still in the catalog (no sync yet), gone from disk

        Assert.Equal(SopOutcome.Ok, (await AcceptAsync("Touched.docx")).Outcome);
        Assert.Equal(SourceProblem.Changed, (await AcceptAsync("Edited.docx")).Problem);
        Assert.Equal(SourceProblem.Missing, (await AcceptAsync("Gone.docx")).Problem);

        // Left the catalog altogether: also missing.
        var touched = await _b.CatalogFileAsync("Dept/Touched.docx");
        var uncatalogued = await _b.ImportAsync("Uncatalogued", catalogId: touched.Id + 1000, hash: hash);
        Assert.Equal(SourceProblem.Missing,
            (await _b.Accept.HandleAsync(new AcceptImportedSopCommand(uncatalogued.SopId!.Value, "Pat"))).Problem);
    }

    [Fact]
    public async Task AnUnreadableOriginalGoesOnTheExceptionsList()
    {
        var path = Path.Combine(_b.Root, "Locked.docx");
        await File.WriteAllBytesAsync(path, SopBinder.Docx("x"));
        await _b.SyncAsync(null);
        var file = await _b.CatalogFileAsync("Locked.docx");
        var imported = await _b.ImportAsync("Locked", catalogId: file.Id);

        SopResult r;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))   // Word has it open exclusively
            r = await _b.Accept.HandleAsync(new AcceptImportedSopCommand(imported.SopId!.Value, "Pat"));

        Assert.Equal(SourceProblem.Unreadable, r.Problem);
        var sop = await _b.Reader.GetByIdAsync(imported.SopId!.Value);
        Assert.Equal((SopState.Imported, SourceProblem.Unreadable), (sop!.State, sop.Exception));
    }

    // ---------- catalog IDs ----------

    [Fact]
    public async Task CatalogIdsAreNeverReused()
    {
        await using var db = _b.CatalogDb.CreateDbContext();
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT sql FROM sqlite_master WHERE name = 'SopFiles'";
            Assert.Contains("AUTOINCREMENT", (string)(await cmd.ExecuteScalarAsync())!);
        }

        await File.WriteAllBytesAsync(Path.Combine(_b.Root, "A.docx"), SopBinder.Docx("a"));
        await _b.SyncAsync(null);
        var first = (await _b.CatalogFileAsync("A.docx")).Id;
        File.Delete(Path.Combine(_b.Root, "A.docx"));
        await _b.SyncAsync(null);
        await File.WriteAllBytesAsync(Path.Combine(_b.Root, "A.docx"), SopBinder.Docx("unrelated"));
        await _b.SyncAsync(null);
        Assert.True((await _b.CatalogFileAsync("A.docx")).Id > first);
    }
}
