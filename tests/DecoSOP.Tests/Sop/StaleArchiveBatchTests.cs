using System.Security.Cryptography;
using DecoSOP.Data;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using Microsoft.Data.Sqlite;
using Sop.Application.Abstractions;
using Sop.Application.Commands.ConfirmArchiveBatch;
using Sop.Application.Commands.DeclineSourceChange;
using Sop.Application.Commands.IncorporateSourceChange;
using Sop.Application.Commands.PrepareArchiveBatch;
using Sop.Application.Queries.GetArchiveBatch;
using Sop.Application.Queries.GetArchiveOverview;
using Sop.Domain;
using Sop.Infrastructure.Persistence;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// Stale batch membership on a real SQLite Binder (archive verification plan, 4.12–4.17; Jennifer's
/// rule: a reconciled change to the Word file supersedes the stale entry). Real Word files, the real
/// importer and catalog, the real commands, queries and schema upgrade. Staff keep reading the
/// official Binder page throughout.
/// </summary>
public sealed class StaleArchiveBatchTests : IDisposable
{
    private const string Original = "Dept/A.docx";
    private readonly SopBinder _b = new();

    public void Dispose() => _b.Dispose();

    private string Full(string root, string rel) => Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
    private string ArchiveRoot => Path.Combine(_b.Dir, "Archive");
    private ArchiveFolder Folder => new(() => _b.Root, ArchiveRoot);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static readonly byte[] Reviewed = SopBinder.Docx("Scrub in", "Gown up");
    private static readonly byte[] Changed = SopBinder.Docx("Scrub in", "Gown up", "Double-glove");

    // ---- the full sequence, for Incorporate and for Decline ----

    [Theory]
    [InlineData("incorporate")]
    [InlineData("decline")]
    public async Task Prepare_WordChanges_Reconcile_PrepareReplacement_ConfirmOnce(string how)
    {
        var (sop, batch1, entry1) = await LiveAndBatchedAsync();
        var page = await _b.PageAsync(sop.PageId);
        var versionsBefore = await _b.CountAsync(SopDbContext.VersionsTable);

        // The Word file changes after the batch was prepared.
        await File.WriteAllBytesAsync(Full(_b.Root, Original), Changed);

        // A new Prepare rechecks it: the change goes on the exceptions list; no batch, the entry still waits.
        var detect = await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
        Assert.Null(detect.BatchId);
        Assert.Contains("incorporate or decline", detect.Skipped.Single().Reason);
        Assert.Equal(SourceProblem.Changed, (await _b.Reader.GetByIdAsync(sop.SopId))!.Exception);
        Assert.Equal(ArchiveEntryStatus.Pending, await StatusAsync(entry1));

        // Meanwhile the stale entry cannot be confirmed, even with the changed file moved to the archive.
        await MoveOriginalToArchiveAsync(Changed);
        var early = await _b.ConfirmArchive(Folder).HandleAsync(Move(batch1, entry1));
        Assert.False(early.Moves[0].Verified);
        await File.WriteAllBytesAsync(Full(_b.Root, Original), Changed);   // put it back for the reconcile
        File.Delete(Full(ArchiveRoot, Original));

        // Reconcile: the stale entry is superseded in the same transaction, its evidence kept.
        var result = await ReconcileAsync(how, sop.SopId, Hash(Changed), page.Version, "op-1");
        Assert.True(result.Succeeded, result.Message);
        var stale = await EntryAsync(entry1);
        Assert.Equal(ArchiveEntryStatus.Superseded, stale.Status);
        Assert.Equal((Hash(Reviewed), Original), (stale.ExpectedHash, stale.SourceRelativePath));
        Assert.Contains(how == "incorporate" ? "incorporated" : "declined", stale.SupersededReason);
        Assert.NotNull(stale.SupersededAt);
        var reconciled = (await _b.Reader.GetByIdAsync(sop.SopId))!;
        Assert.Equal((SopState.Official, SourceProblem.None, Hash(Changed)), (reconciled.State, reconciled.Exception, reconciled.ArchiveCheckHash));
        Assert.Equal(versionsBefore + (how == "incorporate" ? 1 : 0), await _b.CountAsync(SopDbContext.VersionsTable));
        if (how == "decline") Assert.Equal(page.Version, (await _b.PageAsync(sop.PageId)).Version);

        // A retry of the same reconcile changes nothing more.
        Assert.True((await ReconcileAsync(how, sop.SopId, Hash(Changed), page.Version, "op-1")).Succeeded);
        Assert.Equal(1, await _b.CountAsync(SopDbContext.ResolutionsTable));
        Assert.Equal(versionsBefore + (how == "incorporate" ? 1 : 0), await _b.CountAsync(SopDbContext.VersionsTable));

        // The superseded entry can never be confirmed.
        await MoveOriginalToArchiveAsync(Changed);
        var refused = await _b.ConfirmArchive(Folder).HandleAsync(Move(batch1, entry1));
        Assert.Equal(ConfirmArchiveBatchCommandHandler.Superseded, refused.Moves[0].Reason);
        Assert.Null((await _b.Reader.GetByIdAsync(sop.SopId))!.ArchivedAt);

        // A replacement batch lists the SOP with the reconciled fingerprint; a retried request returns it.
        await File.WriteAllBytesAsync(Full(_b.Root, Original), Changed);
        File.Delete(Full(ArchiveRoot, Original));
        var replacement = await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k3", "Pat"));
        Assert.NotNull(replacement.BatchId);
        Assert.Equal(replacement.BatchId, (await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k3", "Pat"))).BatchId);
        var batch2 = (await _b.Reader.GetBatchAsync(replacement.BatchId!.Value))!;
        var entry2 = batch2.Entries.Single();
        Assert.Equal((sop.SopId, Hash(Changed), ArchiveEntryStatus.Pending), (entry2.SopId, entry2.ExpectedHash, entry2.Status));

        // Confirm the replacement once; a repeat counts once.
        await MoveOriginalToArchiveAsync(Changed);
        Assert.True((await _b.ConfirmArchive(Folder).HandleAsync(Move(batch2.ArchiveBatchId, entry2.ArchiveEntryId))).Moves[0].Verified);
        var archivedAt = (await _b.Reader.GetByIdAsync(sop.SopId))!.ArchivedAt;
        Assert.True((await _b.ConfirmArchive(Folder).HandleAsync(Move(batch2.ArchiveBatchId, entry2.ArchiveEntryId))).Moves[0].Verified);
        var archived = (await _b.Reader.GetByIdAsync(sop.SopId))!;
        Assert.Equal((archivedAt, batch2.ArchiveBatchId, SopState.Official), (archived.ArchivedAt, archived.ArchiveBatch, archived.State));
        Assert.Equal(ArchiveEntryStatus.Superseded, await StatusAsync(entry1));
        Assert.Equal(1, await _b.CountAsync(SopDbContext.EntriesTable, "Status = 'Verified'"));

        // A verified SOP is not admitted again.
        var again = await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k4", "Pat"));
        Assert.Null(again.BatchId);

        // The screens and the CSV: both entries in history, one archived; opening and exporting twice writes nothing.
        var before = await SnapshotAsync();
        for (var i = 0; i < 2; i++)
        {
            var old = (await ManifestAsync(batch1))!;
            Assert.Equal((ArchiveEntryStatus.Superseded, false), (old.Rows.Single().Status, old.Rows.Single().CanConfirm));
            Assert.False(string.IsNullOrEmpty(old.Rows.Single().SupersededReason));
            Assert.DoesNotContain(Original, System.Text.Encoding.UTF8.GetString(SopExports.ManifestCsv(old)));   // not on the move list
            Assert.True((await ManifestAsync(batch2.ArchiveBatchId))!.IsComplete);
            var overview = await new GetArchiveOverviewQueryHandler(_b.Reader).HandleAsync(new GetArchiveOverviewQuery());
            Assert.Single(overview.Inventory);
            Assert.Equal((0, 0, 1), (overview.Batches.Single(b => b.BatchId == batch1).Entries,
                overview.Batches.Single(b => b.BatchId == batch1).Verified, overview.Batches.Single(b => b.BatchId == batch1).Superseded));
            Assert.Equal((0, 1), (overview.Departments.Single().Waiting, overview.Departments.Single().Archived));
        }
        Assert.Equal(before, await SnapshotAsync());
    }

    // ---- rollback ----

    [Theory]
    [InlineData("incorporate")]
    [InlineData("decline")]
    public async Task AFailedWrite_RollsBackThePage_TheDecision_AndTheSupersession_AndARetryThenSucceeds(string how)
    {
        var (sop, _, entry1) = await LiveAndBatchedAsync();
        await File.WriteAllBytesAsync(Full(_b.Root, Original), Changed);
        await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
        var page = await _b.PageAsync(sop.PageId);
        var versions = await _b.CountAsync(SopDbContext.VersionsTable);

        // The last write of the transaction (superseding the entry) fails, after the page and the decision were written.
        await _b.ExecAsync($"""
            CREATE TRIGGER test_fail_supersede BEFORE UPDATE ON "{SopDbContext.EntriesTable}"
            WHEN NEW."Status" = 'Superseded' BEGIN SELECT RAISE(ABORT, 'injected failure'); END;
            """);
        await Assert.ThrowsAnyAsync<Exception>(() => ReconcileAsync(how, sop.SopId, Hash(Changed), page.Version, "op-1"));

        var after = (await _b.Reader.GetByIdAsync(sop.SopId))!;
        Assert.Equal((SourceProblem.Changed, Hash(Reviewed)), (after.Exception, after.ArchiveCheckHash));
        Assert.Equal((page.Version, page.Html), ((await _b.PageAsync(sop.PageId)).Version, (await _b.PageAsync(sop.PageId)).Html));
        Assert.Equal(versions, await _b.CountAsync(SopDbContext.VersionsTable));
        Assert.Equal(0, await _b.CountAsync(SopDbContext.ResolutionsTable));
        Assert.Equal(ArchiveEntryStatus.Pending, await StatusAsync(entry1));

        await _b.ExecAsync("DROP TRIGGER test_fail_supersede;");
        Assert.True((await ReconcileAsync(how, sop.SopId, Hash(Changed), page.Version, "op-1")).Succeeded);
        Assert.Equal(ArchiveEntryStatus.Superseded, await StatusAsync(entry1));
    }

    [Fact]
    public async Task AStaleReconcile_LeavesEverythingAsItWas()
    {
        var (sop, _, entry1) = await LiveAndBatchedAsync();
        await File.WriteAllBytesAsync(Full(_b.Root, Original), Changed);
        await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
        var page = await _b.PageAsync(sop.PageId);

        Assert.False((await ReconcileAsync("decline", sop.SopId, Hash(Reviewed), page.Version, "op-1")).Succeeded);   // not the revision on disk
        Assert.False((await _b.Decline.HandleAsync(new DeclineSourceChangeCommand(sop.SopId, Hash(Changed), page.Version, " ", "Rev", "op-2"))).Succeeded);
        Assert.Equal(ArchiveEntryStatus.Pending, await StatusAsync(entry1));
        Assert.Equal(SourceProblem.Changed, (await _b.Reader.GetByIdAsync(sop.SopId))!.Exception);
    }

    [Fact]
    public async Task AFailedPrepare_LeavesNoBatch()
    {
        var (sop, _, entry1) = await LiveAndBatchedAsync();
        await File.WriteAllBytesAsync(Full(_b.Root, Original), Changed);
        await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
        Assert.True((await ReconcileAsync("decline", sop.SopId, Hash(Changed), (await _b.PageAsync(sop.PageId)).Version, "op-1")).Succeeded);
        var before = await SnapshotAsync();

        await _b.ExecAsync($"""CREATE TRIGGER test_fail_entry BEFORE INSERT ON "{SopDbContext.EntriesTable}" BEGIN SELECT RAISE(ABORT, 'injected failure'); END;""");
        await Assert.ThrowsAnyAsync<Exception>(() => _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k3", "Pat")));
        Assert.Equal(before, await SnapshotAsync());   // no batch, no entry
        Assert.True(File.Exists(Full(_b.Root, Original)));   // and no file touched

        await _b.ExecAsync("DROP TRIGGER test_fail_entry;");
        Assert.NotNull((await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k3", "Pat"))).BatchId);
        Assert.Equal(ArchiveEntryStatus.Superseded, await StatusAsync(entry1));
    }

    [Fact]
    public async Task AFailedConfirm_RecordsNothing_AndARetryRecordsTheMoveOnce()
    {
        var (sop, batch1, entry1) = await LiveAndBatchedAsync();
        await MoveOriginalToArchiveAsync(Reviewed);

        await _b.ExecAsync($"""CREATE TRIGGER test_fail_archive BEFORE UPDATE OF "ArchivedAt" ON "{SopDbContext.RecordsTable}" BEGIN SELECT RAISE(ABORT, 'injected failure'); END;""");
        await Assert.ThrowsAnyAsync<Exception>(() => _b.ConfirmArchive(Folder).HandleAsync(Move(batch1, entry1)));
        Assert.Equal(ArchiveEntryStatus.Pending, await StatusAsync(entry1));
        Assert.Null((await _b.Reader.GetByIdAsync(sop.SopId))!.ArchivedAt);

        await _b.ExecAsync("DROP TRIGGER test_fail_archive;");
        Assert.True((await _b.ConfirmArchive(Folder).HandleAsync(Move(batch1, entry1))).Moves[0].Verified);
        Assert.True((await _b.ConfirmArchive(Folder).HandleAsync(Move(batch1, entry1))).Moves[0].Verified);
        Assert.Equal(1, await _b.CountAsync(SopDbContext.EntriesTable, "Status = 'Verified'"));
        Assert.NotNull((await _b.Reader.GetByIdAsync(sop.SopId))!.ArchivedAt);
    }

    [Fact]
    public async Task AFurtherWordEditAfterADecline_IsCaughtAtTheNextPrepare()
    {
        var (sop, _, _) = await LiveAndBatchedAsync();
        await File.WriteAllBytesAsync(Full(_b.Root, Original), Changed);
        await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
        Assert.True((await ReconcileAsync("decline", sop.SopId, Hash(Changed), (await _b.PageAsync(sop.PageId)).Version, "op-1")).Succeeded);

        await File.WriteAllBytesAsync(Full(_b.Root, Original), SopBinder.Docx("Something else"));
        var r = await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k3", "Pat"));

        Assert.Null(r.BatchId);
        Assert.Equal(SourceProblem.Changed, (await _b.Reader.GetByIdAsync(sop.SopId))!.Exception);
        Assert.Equal(SopState.Official, (await _b.Reader.GetByIdAsync(sop.SopId))!.State);
    }

    // ---- concurrency ----

    [Fact]
    public async Task TwoPreparationsRacingForTheSameSop_CreateOnePendingEntry()
    {
        var (sop, _, entry1) = await LiveAndBatchedAsync();
        await File.WriteAllBytesAsync(Full(_b.Root, Original), Changed);
        await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
        var page = await _b.PageAsync(sop.PageId);
        Assert.True((await ReconcileAsync("decline", sop.SopId, Hash(Changed), page.Version, "op-1")).Succeeded);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            Task.Run(() => _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, $"race-{i}", "Pat")))));

        Assert.Single(results, r => r.BatchId is not null);
        Assert.Equal(1, await _b.CountAsync(SopDbContext.EntriesTable, $"SopId = {sop.SopId} AND Status = 'Pending'"));
        Assert.Equal(ArchiveEntryStatus.Superseded, await StatusAsync(entry1));
    }

    [Fact]
    public async Task TheDatabaseRefusesASecondPendingEntryForOneSop_ButAllowsOneBesideSupersededHistory()
    {
        var (sop, batch1, entry1) = await LiveAndBatchedAsync();
        var insert = $"""
            INSERT INTO "{SopDbContext.EntriesTable}" ("ArchiveBatchId", "SopId", "SourceRelativePath", "ExpectedHash", "Status")
            VALUES ({batch1}, {sop.SopId}, '{Original}', 'x', 'Pending');
            """;
        var ex = await Assert.ThrowsAsync<SqliteException>(() => _b.ExecAsync(insert));
        Assert.Contains("UNIQUE", ex.Message);

        await _b.ExecAsync($"""UPDATE "{SopDbContext.EntriesTable}" SET "Status" = 'Superseded' WHERE "ArchiveEntryId" = {entry1};""");
        await _b.ExecAsync(insert);   // history does not block a replacement
        Assert.Equal(2, await _b.CountAsync(SopDbContext.EntriesTable, $"SopId = {sop.SopId}"));
    }

    [Fact]
    public async Task AConfirmationRacingWithSupersession_IsRefused()
    {
        var (sop, batch1, entry1) = await LiveAndBatchedAsync();
        var page = await _b.PageAsync(sop.PageId);
        await MoveOriginalToArchiveAsync(Reviewed);   // a correct move of the reviewed revision

        // While the confirmation checks the files (outside the lock), the change is found and declined.
        var racing = new RacingArchive(Folder, async () =>
        {
            await File.WriteAllBytesAsync(Full(_b.Root, Original), Changed);
            await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
            Assert.True((await ReconcileAsync("decline", sop.SopId, Hash(Changed), page.Version, "op-1")).Succeeded);
            File.Delete(Full(_b.Root, Original));
        });
        var r = await _b.ConfirmArchive(racing).HandleAsync(Move(batch1, entry1));

        Assert.False(r.Moves[0].Verified);
        Assert.Equal(ConfirmArchiveBatchCommandHandler.Superseded, r.Moves[0].Reason);
        Assert.Equal(ArchiveEntryStatus.Superseded, await StatusAsync(entry1));
        Assert.Null((await _b.Reader.GetByIdAsync(sop.SopId))!.ArchivedAt);
    }

    // ---- schema upgrade ----

    [Fact]
    public async Task AFreshBinder_HasThePendingOnlyIndex_AndNotTheOldOne()
    {
        Assert.Contains("WHERE \"Status\" = 'Pending'", await IndexSqlAsync(SopSchema.PendingArchiveEntryIndex));
        Assert.Null(await IndexSqlAsync(SopSchema.LegacyArchiveEntryIndex));
    }

    [Fact]
    public async Task UpgradingAPopulatedDatabase_KeepsItsEntries_ReplacesTheIndex_AndIsIdempotent()
    {
        var (sop, batch1, entry1) = await LiveAndBatchedAsync();
        await ToFirstArchiveReleaseShapeAsync();
        const string kept = "ArchiveEntryId, ArchiveBatchId, SopId, SourceRelativePath, ExpectedHash, Status";
        var before = await SnapshotAsync(kept);
        // Under the first release's index a SOP could never be listed again.
        await Assert.ThrowsAsync<SqliteException>(() => _b.ExecAsync($"""
            INSERT INTO "{SopDbContext.EntriesTable}" ("ArchiveBatchId", "SopId", "SourceRelativePath", "ExpectedHash", "Status")
            VALUES ({batch1}, {sop.SopId}, '{Original}', 'x', 'Superseded');
            """));

        await BinderDatabase.UpgradeAsync(_b.OnlinePath);
        await BinderDatabase.UpgradeAsync(_b.OnlinePath);   // a second run changes nothing

        Assert.Equal(before, await SnapshotAsync(kept));
        Assert.Null(await IndexSqlAsync(SopSchema.LegacyArchiveEntryIndex));
        Assert.NotNull(await IndexSqlAsync(SopSchema.PendingArchiveEntryIndex));
        Assert.Equal(1, await EntryColumnAsync("SupersededReason"));

        // And the lifecycle works on the upgraded file.
        await File.WriteAllBytesAsync(Full(_b.Root, Original), Changed);
        await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
        Assert.True((await ReconcileAsync("decline", sop.SopId, Hash(Changed), (await _b.PageAsync(sop.PageId)).Version, "op-1")).Succeeded);
        Assert.Equal(ArchiveEntryStatus.Superseded, await StatusAsync(entry1));
        Assert.NotNull((await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k3", "Pat"))).BatchId);
    }

    [Fact]
    public async Task AnAmbiguousLegacyDatabase_StopsTheUpgrade_AndNothingIsChangedOrRemoved()
    {
        var (sop, batch1, _) = await LiveAndBatchedAsync();
        await ToFirstArchiveReleaseShapeAsync();
        await _b.ExecAsync($"""DROP INDEX "{SopSchema.LegacyArchiveEntryIndex}";""");   // a file without any unique rule
        await _b.ExecAsync($"""
            INSERT INTO "{SopDbContext.EntriesTable}" ("ArchiveBatchId", "SopId", "SourceRelativePath", "ExpectedHash", "Status")
            VALUES ({batch1}, {sop.SopId}, '{Original}', 'x', 'Pending');
            """);
        var before = await SnapshotAsync(columns: "ArchiveEntryId, ArchiveBatchId, SopId, SourceRelativePath, ExpectedHash, Status");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => BinderDatabase.UpgradeAsync(_b.OnlinePath));

        Assert.Contains($"SOP {sop.SopId}", ex.Message);
        Assert.Equal(before, await SnapshotAsync(columns: "ArchiveEntryId, ArchiveBatchId, SopId, SourceRelativePath, ExpectedHash, Status"));
        Assert.Null(await IndexSqlAsync(SopSchema.PendingArchiveEntryIndex));
        Assert.Equal(0, await EntryColumnAsync("SupersededReason"));
    }

    // ---- helpers ----

    private async Task<(SopRecord Sop, int BatchId, int EntryId)> LiveAndBatchedAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(_b.Root, Original))!);
        await File.WriteAllBytesAsync(Full(_b.Root, Original), Reviewed);
        await _b.SyncAsync();
        Assert.Equal(0, await WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]));
        var sop = (await _b.Reader.GetBySourcePathAsync(Original))!;
        Assert.True((await _b.ReviewAsync(sop.SopId)).Succeeded);
        Assert.Equal(global::Sop.Application.Commands.PublishReviewedSops.PublishOutcome.Published, (await _b.GoLiveAsync(sop.SopId)).Outcome);
        var prepared = await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k1", "Pat"));
        var batch = (await _b.Reader.GetBatchAsync(prepared.BatchId!.Value))!;
        Assert.Equal(Hash(Reviewed), batch.Entries.Single().ExpectedHash);
        return ((await _b.Reader.GetByIdAsync(sop.SopId))!, batch.ArchiveBatchId, batch.Entries.Single().ArchiveEntryId);
    }

    private Task<global::Sop.Application.SopResult> ReconcileAsync(string how, int sopId, string observed, int pageVersion, string op)
        => how == "incorporate"
            ? _b.Incorporate.HandleAsync(new IncorporateSourceChangeCommand(sopId, observed, pageVersion, "Sterile field", "<p>Double-glove</p>", "Rev", op))
            : _b.Decline.HandleAsync(new DeclineSourceChangeCommand(sopId, observed, pageVersion, "Formatting only", "Rev", op));

    private static ConfirmArchiveBatchCommand Move(int batchId, int entryId) => new(batchId, [new ArchiveMove(entryId, Original)], "Pat");

    private async Task MoveOriginalToArchiveAsync(byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(ArchiveRoot, Original))!);
        await File.WriteAllBytesAsync(Full(ArchiveRoot, Original), bytes);
        File.Delete(Full(_b.Root, Original));
    }

    private async Task<ArchiveEntry> EntryAsync(int entryId)
        => (await _b.Reader.GetBatchesAsync()).SelectMany(b => b.Entries).Single(e => e.ArchiveEntryId == entryId);

    private async Task<ArchiveEntryStatus> StatusAsync(int entryId) => (await EntryAsync(entryId)).Status;

    private Task<ArchiveManifest?> ManifestAsync(int batchId)
        => new GetArchiveBatchQueryHandler(_b.Reader, _b.PageDirectory).HandleAsync(new GetArchiveBatchQuery(batchId));

    /// <summary>Every archive entry and SOP archive field, as text: equal snapshots mean nothing was written.</summary>
    private async Task<string> SnapshotAsync(string columns = "*")
    {
        await using var c = new SqliteConnection($"Data Source={_b.OnlinePath};Mode=ReadOnly;Pooling=False");
        await c.OpenAsync();
        var sb = new System.Text.StringBuilder();
        foreach (var sql in new[]
                 {
                     $"SELECT {columns} FROM \"{SopDbContext.EntriesTable}\" ORDER BY 1",
                     $"SELECT \"SopId\", \"ArchivedPath\", \"ArchivedAt\", \"ArchiveBatch\", \"Exception\" FROM \"{SopDbContext.RecordsTable}\" ORDER BY 1",
                     $"SELECT COUNT(*) FROM \"{SopDbContext.BatchesTable}\"",
                 })
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                sb.AppendLine(string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "null" : r.GetValue(i).ToString())));
        }
        return sb.ToString();
    }

    private async Task<int> EntryColumnAsync(string column)
    {
        await using var c = new SqliteConnection($"Data Source={_b.OnlinePath};Mode=ReadOnly;Pooling=False");
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{SopDbContext.EntriesTable}') WHERE name = $c";
        cmd.Parameters.AddWithValue("$c", column);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private async Task<string?> IndexSqlAsync(string name)
    {
        await using var c = new SqliteConnection($"Data Source={_b.OnlinePath};Mode=ReadOnly;Pooling=False");
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = $n";
        cmd.Parameters.AddWithValue("$n", name);
        return await cmd.ExecuteScalarAsync() as string;
    }

    /// <summary>
    /// Turns the archive table back into the shape the first archive release (5407227) created: one
    /// entry per SOP ever (EF's unique IX_SopArchiveEntries_SopId), no superseded columns.
    /// </summary>
    private async Task ToFirstArchiveReleaseShapeAsync()
    {
        await _b.ExecAsync($"""
            DROP INDEX "{SopSchema.PendingArchiveEntryIndex}";
            CREATE UNIQUE INDEX "{SopSchema.LegacyArchiveEntryIndex}" ON "{SopDbContext.EntriesTable}" ("SopId");
            ALTER TABLE "{SopDbContext.EntriesTable}" DROP COLUMN "SupersededAt";
            ALTER TABLE "{SopDbContext.EntriesTable}" DROP COLUMN "SupersededReason";
            """);
        SqliteConnection.ClearPool(new SqliteConnection(_b.Cs));
    }

    /// <summary>Runs <paramref name="meanwhile"/> while the archive copy is being hashed, outside the write lock.</summary>
    private sealed class RacingArchive(IArchiveLocations inner, Func<Task> meanwhile) : IArchiveLocations
    {
        public Task<SourcePresence> SourcePresenceAsync(string path, CancellationToken ct = default) => inner.SourcePresenceAsync(path, ct);

        public async Task<SourceFileHash?> HashInArchiveAsync(string path, CancellationToken ct = default)
        {
            var hash = await inner.HashInArchiveAsync(path, ct);
            await meanwhile();
            return hash;
        }
    }
}
