using Sop.Application;
using Sop.Application.Abstractions;
using Sop.Application.Commands.ConfirmArchiveBatch;
using Sop.Application.Commands.DeclineSourceChange;
using Sop.Application.Commands.IncorporateSourceChange;
using Sop.Application.Commands.MarkSopReviewed;
using Sop.Application.Commands.PrepareArchiveBatch;
using Sop.Application.Commands.PublishReviewedSops;
using Sop.Application.Queries.GetArchiveOverview;
using Sop.Application.Queries.GetChangesSinceSwitch;
using Sop.Application.Queries.GetMigrationReadiness;
using Sop.Application.Queries.GetSopExceptions;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// Go/no-go readiness, exceptions, Incorporate/Decline, the changes report and archive batches
/// (Appendix A 4.08, 4.11–4.17), on the in-memory fakes.
/// </summary>
public sealed class MigrationOperationsTests
{
    private const string Hash = "aaaa";
    private readonly FakeSopWorld _w = new();
    private readonly FakeArchive _archive = new();

    private SopRecord Imported(string title, int catalogId, string dept = "Dept")
    {
        var page = _w.AddPage(title, section: 1);
        var sop = SopRecord.ImportFromWord(page.PageId, $"{dept}/{title}.docx", catalogId, Hash, 100, DateTime.UtcNow, DateTime.UtcNow);
        FakeSopWorld.SetId(sop, nameof(SopRecord.SopId), _w.NextId());
        _w.Sops[sop.SopId] = sop;
        _w.Files[catalogId] = new SourceFileHash(SourceFileStatus.Found, Hash);
        return sop;
    }

    private SopRecord Sop(int id) => _w.Sops[id];

    private async Task ReviewAsync(SopRecord sop)
    {
        var r = await new MarkSopReviewedCommandHandler(_w, _w, _w, TimeProvider.System)
            .HandleAsync(new MarkSopReviewedCommand(sop.SopId, _w.Pages[sop.PageId].Version, Hash, "Rev"));
        Assert.Equal(SopOutcome.Ok, r.Outcome);
    }

    /// <summary>Reviews and publishes these; every other unpublished import is held back.</summary>
    private async Task GoLiveAsync(params SopRecord[] publish)
    {
        foreach (var s in publish) await ReviewAsync(s);
        var ids = publish.Select(s => s.SopId).ToHashSet();
        var r = await new PublishReviewedSopsCommandHandler(_w, _w, _w, _w, TimeProvider.System).HandleAsync(new PublishReviewedSopsCommand("go",
            publish.Select(s => new PublishItem(s.SopId, Hash, Sop(s.SopId).ReviewedPageVersion!.Value)).ToList(),
            _w.Sops.Values.Where(s => s.IsWorkingCopy && !ids.Contains(s.SopId)).Select(s => s.SopId).ToList(), "Jennifer"));
        Assert.Equal(PublishOutcome.Published, r.Outcome);
    }

    private (int Tables, int Versions, int Exceptions) Snapshot()
        => (_w.Sops.Count + _w.Members.Count + _w.Batches.Count + _w.Resolutions.Count, _w.Versions.Count,
            _w.Sops.Values.Count(s => s.Exception != SourceProblem.None));

    // ---- 4.08 readiness ----

    [Fact]
    public async Task Readiness_ClassifiesEachSop_AndChangesNothing()
    {
        var ready = Imported("Ready", 1);
        var wordEdited = Imported("Word edited", 2);
        var pageEdited = Imported("Page edited", 3);
        var missing = Imported("Missing", 4);
        var notReviewed = Imported("Not reviewed", 5);
        var form = Imported("Form", 6);
        var retired = Imported("Retired", 7);
        foreach (var s in new[] { ready, wordEdited, pageEdited, missing }) await ReviewAsync(s);
        _w.Files[2] = new SourceFileHash(SourceFileStatus.Found, "bbbb");
        _w.Pages[pageEdited.PageId] = _w.Pages[pageEdited.PageId] with { Version = 2 };
        _w.Files.Remove(4);
        form.MarkNotSop(DateTime.UtcNow, "Rev");
        retired.Retire(DateTime.UtcNow, "Rev");
        var before = Snapshot();

        var handler = new GetMigrationReadinessQueryHandler(_w, _w, _w, TimeProvider.System);
        var r = await handler.HandleAsync(new GetMigrationReadinessQuery());
        await handler.HandleAsync(new GetMigrationReadinessQuery());

        ReadinessCategory Of(SopRecord s) => r.Rows.Single(x => x.SopId == s.SopId).Category;
        Assert.Equal(ReadinessCategory.Ready, Of(ready));
        Assert.Equal(ReadinessCategory.WordChanged, Of(wordEdited));
        Assert.Equal(ReadinessCategory.PageChanged, Of(pageEdited));
        Assert.Equal(ReadinessCategory.Missing, Of(missing));
        Assert.Equal(ReadinessCategory.NotReviewed, Of(notReviewed));
        Assert.DoesNotContain(r.Rows, x => x.SopId == form.SopId || x.SopId == retired.SopId);
        Assert.Equal((1, 1), (r.NotSopCount, r.RetiredCount));
        Assert.Equal(before, Snapshot());   // no exception recorded, nothing written
        Assert.Equal(SourceProblem.None, Sop(wordEdited.SopId).Exception);
    }

    // ---- 4.11 exceptions ----

    [Fact]
    public async Task Exceptions_ShowHoldbacksAndChangedOfficialSopsApart_AndReadingChangesNothing()
    {
        var live = Imported("Live", 1);
        var held = Imported("Held", 2);
        await GoLiveAsync(live);
        Sop(live.SopId).RecordSourceProblem(SourceProblem.Changed, DateTime.UtcNow);
        var before = Snapshot();

        var handler = new GetSopExceptionsQueryHandler(_w, _w);
        var rows = await handler.HandleAsync(new GetSopExceptionsQuery());
        await handler.HandleAsync(new GetSopExceptionsQuery());

        var liveRow = rows.Single(r => r.SopId == live.SopId);
        Assert.Equal((ExceptionPhase.AfterPublish, ExceptionAction.IncorporateOrDecline, "Binder page"), (liveRow.Phase, liveRow.Action, liveRow.OfficialCopy));
        var heldRow = rows.Single(r => r.SopId == held.SopId);
        Assert.Equal((ExceptionPhase.HeldBack, ExceptionAction.Review, "Word file"), (heldRow.Phase, heldRow.Action, heldRow.OfficialCopy));
        Assert.Equal(before, Snapshot());
        Assert.Equal(SopState.Official, Sop(live.SopId).State);
    }

    // ---- 4.12 / 4.13 incorporate and decline ----

    private async Task<SopRecord> LiveWithChangedWordAsync()
    {
        var live = Imported("Live", 1);
        await GoLiveAsync(live);
        _w.Files[1] = new SourceFileHash(SourceFileStatus.Found, "cccc");
        Sop(live.SopId).RecordSourceProblem(SourceProblem.Changed, DateTime.UtcNow);   // as a prepare finds it
        return Sop(live.SopId);
    }

    private IncorporateSourceChangeCommandHandler Incorporate() => new(_w, _w, _w, _w, TimeProvider.System);
    private DeclineSourceChangeCommandHandler Decline() => new(_w, _w, _w, TimeProvider.System);

    [Fact]
    public async Task Incorporate_SavesANewOfficialVersion_AndTheArchiveCheckMovesToTheNewWordFile()
    {
        var sop = await LiveWithChangedWordAsync();
        var page = _w.Pages[sop.PageId];

        var r = await Incorporate().HandleAsync(new IncorporateSourceChangeCommand(sop.SopId, "cccc", page.Version, page.Title, "<p>with the Word change</p>", "Rev", "op-1"));

        Assert.Equal(SopOutcome.Ok, r.Outcome);
        sop = Sop(sop.SopId);
        var v2 = _w.Versions.Single(v => v.SopId == sop.SopId && v.Number == 2);
        Assert.Equal((OfficialVersionReason.Edited, "<p>with the Word change</p>"), (v2.Reason, v2.Html));
        Assert.Equal(("cccc", SourceProblem.None), (sop.ArchiveCheckHash, sop.Exception));
        var resolution = Assert.Single(_w.Resolutions);
        Assert.Equal((SourceResolutionKind.Incorporated, v2.OfficialVersionId), (resolution.Kind, resolution.OfficialVersionId));
        Assert.Equal(Hash, sop.ReviewedHash);   // the go-live review is kept

        // A retry records nothing more.
        Assert.Equal(SopOutcome.Ok, (await Incorporate().HandleAsync(new IncorporateSourceChangeCommand(sop.SopId, "cccc", page.Version, page.Title, "<p>x</p>", "Rev", "op-1"))).Outcome);
        Assert.Single(_w.Resolutions);
        Assert.Equal(2, _w.Versions.Count(v => v.SopId == sop.SopId));
    }

    [Fact]
    public async Task Incorporate_WithoutAPageChange_OrAgainstAStaleWordFile_IsRefusedAndWritesNothing()
    {
        var sop = await LiveWithChangedWordAsync();
        var page = _w.Pages[sop.PageId];

        var same = await Incorporate().HandleAsync(new IncorporateSourceChangeCommand(sop.SopId, "cccc", page.Version, page.Title, page.Html, "Rev", "op-1"));
        Assert.Equal(SopOutcome.Refused, same.Outcome);
        var stale = await Incorporate().HandleAsync(new IncorporateSourceChangeCommand(sop.SopId, "bbbb", page.Version, page.Title, "<p>new</p>", "Rev", "op-2"));
        Assert.Equal(SopOutcome.Stale, stale.Outcome);

        Assert.Single(_w.Versions, v => v.SopId == sop.SopId);
        Assert.Empty(_w.Resolutions);
        Assert.Equal(SourceProblem.Changed, Sop(sop.SopId).Exception);
    }

    [Fact]
    public async Task Decline_NeedsAReason_KeepsThePage_AndALaterWordChangeIsCaughtAtTheNextPrepare()
    {
        var sop = await LiveWithChangedWordAsync();
        var page = _w.Pages[sop.PageId];

        Assert.Equal(SopOutcome.Refused, (await Decline().HandleAsync(new DeclineSourceChangeCommand(sop.SopId, "cccc", page.Version, " ", "Rev", "op-1"))).Outcome);
        var r = await Decline().HandleAsync(new DeclineSourceChangeCommand(sop.SopId, "cccc", page.Version, "Typo fix only in Word", "Rev", "op-1"));
        Assert.Equal(SopOutcome.Ok, r.Outcome);
        await Decline().HandleAsync(new DeclineSourceChangeCommand(sop.SopId, "cccc", page.Version, "Typo fix only in Word", "Rev", "op-1"));

        Assert.Equal(("cccc", SourceProblem.None), (Sop(sop.SopId).ArchiveCheckHash, Sop(sop.SopId).Exception));
        Assert.Equal(page.Html, _w.Pages[sop.PageId].Html);
        Assert.Single(_w.Versions, v => v.SopId == sop.SopId);
        Assert.Equal("Typo fix only in Word", Assert.Single(_w.Resolutions).Reason);

        _w.Files[1] = new SourceFileHash(SourceFileStatus.Found, "dddd");
        var prepared = await Prepare().HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k1", "Pat"));
        Assert.False(prepared.Prepared);
        Assert.Equal(SourceProblem.Changed, Sop(sop.SopId).Exception);
    }

    // ---- 4.14 changes since the switch ----

    [Fact]
    public async Task ChangesReport_ListsEditedNewAndRetired_KeepsUnknownAuthors()
    {
        var edited = Imported("Edited", 1);
        var untouched = Imported("Untouched", 2);
        var retired = Imported("Retired later", 3);
        await GoLiveAsync(edited, untouched, retired);
        var at = _w.Closure!.ClosedAt.AddMinutes(1);

        var v2 = OfficialVersion.Record(Sop(edited.SopId), 2, 2, "Edited", "<p>v2</p>", at, savedBy: null, madeOfficialBy: null, OfficialVersionReason.Edited);
        FakeSopWorld.SetId(v2, nameof(OfficialVersion.OfficialVersionId), _w.NextId());
        _w.Versions.Add(v2);
        Sop(retired.SopId).Retire(at, "Pat");
        var newPage = _w.AddPage("=HYPERLINK(\"x\")");
        var created = SopRecord.CreateBinderOnly(newPage.PageId, at, "Sam");
        FakeSopWorld.SetId(created, nameof(SopRecord.SopId), _w.NextId());
        _w.Sops[created.SopId] = created;

        var report = await new GetChangesSinceSwitchQueryHandler(_w, _w).HandleAsync(new GetChangesSinceSwitchQuery());

        Assert.Equal([ChangeKind.Edited, ChangeKind.NewInBinder, ChangeKind.Retired], report.Rows.Select(r => r.Kind));
        Assert.DoesNotContain(report.Rows, r => r.SopId == untouched.SopId);
        Assert.Null(report.Rows[0].LastChangedBy);   // shown as "unknown", never guessed
        Assert.Equal("=HYPERLINK(\"x\")", report.Rows[1].Title);
        Assert.Single((await new GetChangesSinceSwitchQueryHandler(_w, _w).HandleAsync(new GetChangesSinceSwitchQuery(ChangeKind.Retired))).Rows);
    }

    // ---- 4.15–4.17 archive batches ----

    private PrepareArchiveBatchCommandHandler Prepare() => new(_w, _w, _w, TimeProvider.System);
    private ConfirmArchiveBatchCommandHandler Confirm() => new(_w, _w, _archive, TimeProvider.System);

    [Fact]
    public async Task Prepare_TakesAtMost40_ReusesTheSameRequest_AndReportsChangedFiles()
    {
        var sops = Enumerable.Range(1, 42).Select(i => Imported($"SOP {i:00}", i)).ToArray();
        var other = Imported("Elsewhere", 100, dept: "Front");
        await GoLiveAsync([.. sops, other]);
        _w.Files[1] = new SourceFileHash(SourceFileStatus.Found, "changed");

        var before = await Prepare().HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k1", "Pat"));
        var again = await Prepare().HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k1", "Pat"));

        Assert.Equal(ArchiveBatch.MaxEntries, before.Entries);
        Assert.Equal(before.BatchId, again.BatchId);
        Assert.Single(_w.Batches);
        Assert.Contains(before.Skipped, s => s.SopId == sops[0].SopId && s.Reason.Contains("changed"));
        Assert.Equal(SourceProblem.Changed, Sop(sops[0].SopId).Exception);
        Assert.Contains(before.Skipped, s => s.Reason.Contains("next batch"));
        Assert.DoesNotContain(_w.Batches[0].Entries, e => e.SopId == other.SopId);

        var next = await Prepare().HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
        Assert.Equal(1, next.Entries);   // the 42nd; the changed one stays out
    }

    [Fact]
    public async Task Prepare_BeforeGoLive_OrForAHoldback_ListsNothing()
    {
        var waiting = Imported("Waiting", 1);
        Assert.False((await Prepare().HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k1", "Pat"))).Prepared);
        var live = Imported("Live", 2);
        await GoLiveAsync(live);
        var r = await Prepare().HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
        Assert.Equal(1, r.Entries);
        Assert.DoesNotContain(_w.Batches.Single().Entries, e => e.SopId == waiting.SopId);
    }

    private async Task<(ArchiveBatch Batch, SopRecord A, SopRecord B, SopRecord C)> PreparedBatchAsync()
    {
        var a = Imported("A", 1);
        var b = Imported("B", 2);
        var c = Imported("C", 3);
        await GoLiveAsync(a, b, c);
        var r = await Prepare().HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k", "Pat"));
        return (_w.Batches.Single(x => x.ArchiveBatchId == r.BatchId), a, b, c);
    }

    private static int EntryOf(ArchiveBatch batch, SopRecord sop) => batch.Entries.Single(e => e.SopId == sop.SopId).ArchiveEntryId;

    [Fact]
    public async Task Confirm_MarksOnlyVerifiedMoves_AndARetryCountsOnce()
    {
        var (batch, a, b, c) = await PreparedBatchAsync();
        _archive.InArchive["Archive/A.docx"] = Hash;          // moved, same bytes
        _archive.InArchive["Archive/B.docx"] = "other";       // moved, but a different file
        _archive.StillPresent.Add("Dept/C.docx");             // not moved yet

        var moves = new[] { a, b, c }.Select(s => new ArchiveMove(EntryOf(batch, s), $"Archive/{s.SourceRelativePath![5..]}")).ToList();
        var r = await Confirm().HandleAsync(new ConfirmArchiveBatchCommand(batch.ArchiveBatchId, moves, "Pat"));

        Assert.Equal(1, r.Verified);
        Assert.Equal(("Archive/A.docx", batch.ArchiveBatchId), (Sop(a.SopId).ArchivedPath, Sop(a.SopId).ArchiveBatch));
        Assert.False(Sop(b.SopId).IsArchived);
        Assert.False(Sop(c.SopId).IsArchived);
        Assert.Equal(SopState.Official, Sop(a.SopId).State);   // the page stays official

        var retry = await Confirm().HandleAsync(new ConfirmArchiveBatchCommand(batch.ArchiveBatchId, moves.Take(1).ToList(), "Pat"));
        Assert.True(retry.Moves[0].Verified);
        var contradicting = await Confirm().HandleAsync(new ConfirmArchiveBatchCommand(batch.ArchiveBatchId,
            [new ArchiveMove(EntryOf(batch, a), "Archive/elsewhere/A.docx")], "Pat"));
        Assert.False(contradicting.Moves[0].Verified);
        Assert.Equal("Archive/A.docx", Sop(a.SopId).ArchivedPath);
    }

    // ---- Jennifer's three cases (decision of 2026-12-08) ----

    [Fact]
    public async Task Case1_AnUnreadableSyncedFolder_NeverCountsAsGone_EvenWithAMatchingArchiveCopy()
    {
        var (batch, a, _, _) = await PreparedBatchAsync();
        _archive.InArchive["Archive/A.docx"] = Hash;   // the archive copy is right
        _archive.SourceFolderReadable = false;        // but the synced folder cannot be read
        var move = new ArchiveMove(EntryOf(batch, a), "Archive/A.docx");

        var r = await Confirm().HandleAsync(new ConfirmArchiveBatchCommand(batch.ArchiveBatchId, [move], "Pat"));

        Assert.False(r.Moves[0].Verified);
        Assert.Contains("cannot be read", r.Moves[0].Reason);
        Assert.Null(Sop(a.SopId).ArchivedAt);
        Assert.Equal(ArchiveEntryStatus.Pending, _w.Batches.Single().Entries.Single(e => e.SopId == a.SopId).Status);
        Assert.Equal(SopState.Official, Sop(a.SopId).State);

        // A retry once the folder can be read again verifies it.
        _archive.SourceFolderReadable = true;
        Assert.True((await Confirm().HandleAsync(new ConfirmArchiveBatchCommand(batch.ArchiveBatchId, [move], "Pat"))).Moves[0].Verified);
        Assert.NotNull(Sop(a.SopId).ArchivedAt);
    }

    [Fact]
    public async Task Case1b_AnUnreadableArchive_LeavesTheMovePending_WithNoManualOverride()
    {
        var (batch, a, _, _) = await PreparedBatchAsync();
        _archive.ArchiveReadable = false;

        var r = await Confirm().HandleAsync(new ConfirmArchiveBatchCommand(batch.ArchiveBatchId, [new ArchiveMove(EntryOf(batch, a), "Archive/A.docx")], "Pat"));

        Assert.False(r.Moves[0].Verified);
        Assert.Null(Sop(a.SopId).ArchivedAt);
        Assert.DoesNotContain(typeof(ArchiveMove).GetProperties(), p => p.Name.Contains("Confirm"));
        Assert.Equal([ArchiveVerification.HashMatched], Enum.GetValues<ArchiveVerification>());
    }

    [Fact]
    public async Task Case2_AWordChangeAfterReviewBeforePublish_IsNotPublished_AndStaffKeepReadingWord()
    {
        var changed = Imported("Changed", 1);
        var fine = Imported("Fine", 2);
        await ReviewAsync(changed);
        await ReviewAsync(fine);
        _w.Files[1] = new SourceFileHash(SourceFileStatus.Found, "edited");

        var readiness = await new GetMigrationReadinessQueryHandler(_w, _w, _w, TimeProvider.System).HandleAsync(new GetMigrationReadinessQuery());
        Assert.Equal(ReadinessCategory.WordChanged, readiness.Rows.Single(r => r.SopId == changed.SopId).Category);

        // Trying to publish it anyway publishes nothing.
        var publish = new PublishReviewedSopsCommandHandler(_w, _w, _w, _w, TimeProvider.System);
        var refused = await publish.HandleAsync(new PublishReviewedSopsCommand("go-1",
            [new PublishItem(changed.SopId, Hash, Sop(changed.SopId).ReviewedPageVersion!.Value), new PublishItem(fine.SopId, Hash, Sop(fine.SopId).ReviewedPageVersion!.Value)], [], "Jennifer"));
        Assert.Equal(PublishOutcome.ReadinessChanged, refused.Outcome);
        Assert.Equal((SopState.Reviewed, SopState.Reviewed), (Sop(changed.SopId).State, Sop(fine.SopId).State));
        Assert.Empty(_w.Versions);

        // Held back, the others go live; the changed one stays Word-official until its new revision is reviewed.
        var held = await publish.HandleAsync(new PublishReviewedSopsCommand("go-2",
            [new PublishItem(fine.SopId, Hash, Sop(fine.SopId).ReviewedPageVersion!.Value)], [changed.SopId], "Jennifer"));
        Assert.Equal(PublishOutcome.Published, held.Outcome);
        Assert.Equal(SopState.Reviewed, Sop(changed.SopId).State);
        Assert.DoesNotContain(_w.Versions, v => v.SopId == changed.SopId);
        var late = await new global::Sop.Application.Commands.PublishHeldBackSop.PublishHeldBackSopCommandHandler(_w, _w, _w, _w, TimeProvider.System)
            .HandleAsync(new global::Sop.Application.Commands.PublishHeldBackSop.PublishHeldBackSopCommand(changed.SopId, Hash, Sop(changed.SopId).ReviewedPageVersion!.Value, "Jennifer"));
        Assert.False(late.Succeeded);
        Assert.NotEqual(SopState.Official, Sop(changed.SopId).State);
    }

    [Fact]
    public async Task Case3_AWordChangeAfterPublishBeforeArchive_BlocksArchiving_UntilReconciled_ThenOnlyTheReconciledCopyCounts()
    {
        var live = Imported("Live", 1);
        await GoLiveAsync(live);
        _w.Files[1] = new SourceFileHash(SourceFileStatus.Found, "cccc");

        // Blocked: no batch, the change goes on the exceptions list, the page stays official.
        var blocked = await Prepare().HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k1", "Pat"));
        Assert.False(blocked.Prepared);
        Assert.Equal((SopState.Official, SourceProblem.Changed), (Sop(live.SopId).State, Sop(live.SopId).Exception));

        // Reconciled (declined here), a batch expects the reconciled fingerprint.
        var page = _w.Pages[live.PageId];
        Assert.True((await Decline().HandleAsync(new DeclineSourceChangeCommand(live.SopId, "cccc", page.Version, "Formatting only", "Rev", "d1"))).Succeeded);
        var prepared = await Prepare().HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k2", "Pat"));
        var batch = _w.Batches.Single(b => b.ArchiveBatchId == prepared.BatchId);
        Assert.Equal("cccc", batch.Entries.Single().ExpectedHash);

        // An archive copy of the reviewed (older) revision does not count; the reconciled one does.
        var move = new ArchiveMove(EntryOf(batch, live), "Archive/Live.docx");
        _archive.InArchive["Archive/Live.docx"] = Hash;
        Assert.False((await Confirm().HandleAsync(new ConfirmArchiveBatchCommand(batch.ArchiveBatchId, [move], "Pat"))).Moves[0].Verified);
        Assert.Null(Sop(live.SopId).ArchivedAt);
        _archive.InArchive["Archive/Live.docx"] = "cccc";
        Assert.True((await Confirm().HandleAsync(new ConfirmArchiveBatchCommand(batch.ArchiveBatchId, [move], "Pat"))).Moves[0].Verified);
        Assert.Equal(SopState.Official, Sop(live.SopId).State);
    }

    [Fact]
    public async Task ArchiveOverview_ListsDepartmentsBatchesAndInventory_WithoutCheckingFiles()
    {
        var (batch, a, _, _) = await PreparedBatchAsync();
        _archive.InArchive["Archive/A.docx"] = Hash;
        await Confirm().HandleAsync(new ConfirmArchiveBatchCommand(batch.ArchiveBatchId, [new ArchiveMove(EntryOf(batch, a), "Archive/A.docx")], "Pat"));
        _w.Files.Clear();   // reading must not need the files

        var o = await new GetArchiveOverviewQueryHandler(_w).HandleAsync(new GetArchiveOverviewQuery());

        Assert.Equal(("Dept", 0, 1), (o.Departments.Single().Name, o.Departments.Single().Waiting, o.Departments.Single().Archived));
        Assert.Equal((3, 1), (o.Batches.Single().Entries, o.Batches.Single().Verified));
        Assert.Equal("Archive/A.docx", Assert.Single(o.Inventory).ArchivedPath);
    }

    private sealed class FakeArchive : IArchiveLocations
    {
        public HashSet<string> StillPresent { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> InArchive { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool SourceFolderReadable { get; set; } = true;
        public bool ArchiveReadable { get; set; } = true;

        public Task<SourcePresence> SourcePresenceAsync(string path, CancellationToken ct = default)
            => Task.FromResult(!SourceFolderReadable ? SourcePresence.Unreadable
                : StillPresent.Contains(path) ? SourcePresence.Present : SourcePresence.Absent);

        public Task<SourceFileHash?> HashInArchiveAsync(string path, CancellationToken ct = default)
            => Task.FromResult<SourceFileHash?>(!ArchiveReadable ? null
                : InArchive.TryGetValue(path, out var h) ? new SourceFileHash(SourceFileStatus.Found, h) : SourceFileHash.Missing);
    }
}
