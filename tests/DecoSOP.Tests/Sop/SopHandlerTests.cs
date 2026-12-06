using Sop.Application;
using Sop.Application.Abstractions;
using Sop.Application.Commands.AcceptImportedSop;
using Sop.Application.Commands.AcceptImportedSopsInSection;
using Sop.Application.Commands.CreateBinderSop;
using Sop.Application.Commands.FlagImportedSop;
using Sop.Application.Commands.ImportWordSop;
using Sop.Application.Commands.RecheckWordSource;
using Sop.Application.Commands.RestoreSopVersion;
using Sop.Application.Commands.RetireSop;
using Sop.Application.Commands.SaveSopPage;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// The Sop handlers with fakes only — no Blazor, EF Core, SQLite or folder sync. That these
/// run at all is the boundary test of spec §4.4.
/// </summary>
public sealed class SopHandlerTests
{
    private const string Hash = "aaaa";
    private readonly FakeSopWorld _w = new();

    private AcceptImportedSopCommandHandler Accept() => new(_w, _w, _w, _w, TimeProvider.System);
    private SaveSopPageCommandHandler Save() => new(_w, _w, TimeProvider.System);

    private (SopPage Page, SopRecord Sop) Imported(string title = "Sterilization", int? section = 1, int catalogId = 7, string? fileHash = Hash)
    {
        var page = _w.AddPage(title, section: section);
        var sop = _w.AddImported(page, Hash, catalogId);
        if (fileHash is not null) _w.Files[catalogId] = new SourceFileHash(SourceFileStatus.Found, fileHash);
        return (page, sop);
    }

    [Fact]
    public async Task AcceptingMakesTheSopOfficialWithAnAcceptedVersion()
    {
        var (page, sop) = Imported();
        var r = await Accept().HandleAsync(new AcceptImportedSopCommand(sop.SopId, "Pat"));

        Assert.Equal(SopOutcome.Ok, r.Outcome);
        Assert.Equal(SopState.Official, sop.State);
        Assert.Equal("Pat", sop.AcceptedBy);
        var v = Assert.Single(_w.Versions);
        Assert.Equal((1, OfficialVersionReason.Accepted, "Pat", "Importer"), (v.Number, v.Reason, v.MadeOfficialBy, v.SavedBy));
        Assert.Equal(page.Html, v.Html);
        Assert.Equal(v.OfficialVersionId, sop.OfficialVersionId);
        Assert.Equal(1, _w.Notifications);
    }

    [Theory]
    [InlineData("changed", SourceProblem.Changed)]
    [InlineData("missing", SourceProblem.Missing)]
    [InlineData("unreadable", SourceProblem.Unreadable)]
    public async Task AnOriginalThatFailsTheCheckIsNotAccepted(string kind, SourceProblem expected)
    {
        var (_, sop) = Imported(fileHash: null);
        _w.Files[7] = kind switch
        {
            "changed" => new SourceFileHash(SourceFileStatus.Found, "bbbb"),
            "missing" => SourceFileHash.Missing,
            _ => SourceFileHash.Unreadable,
        };

        var r = await Accept().HandleAsync(new AcceptImportedSopCommand(sop.SopId, "Pat"));

        Assert.Equal(SopOutcome.SourceCheckFailed, r.Outcome);
        Assert.Equal(expected, r.Problem);
        Assert.Equal(SopState.Imported, sop.State);          // stays unofficial
        Assert.Equal(expected, sop.Exception);                // on the exceptions list
        Assert.Empty(_w.Versions);
    }

    [Fact]
    public async Task AnOriginalNotInTheCatalogCannotBeAccepted()
    {
        var page = _w.AddPage("Orphan");
        var sop = _w.AddImported(page, Hash, catalogId: null);
        Assert.Equal(SourceProblem.NotInCatalog, sop.Exception);   // visible from import onwards

        var r = await Accept().HandleAsync(new AcceptImportedSopCommand(sop.SopId, "Pat"));
        Assert.Equal(SopOutcome.SourceCheckFailed, r.Outcome);
        Assert.Equal(SopState.Imported, sop.State);
    }

    [Fact]
    public async Task ACatalogThatThrowsCountsAsUnreadable()
    {
        var (_, sop) = Imported();
        var throwing = new ThrowingCatalog();
        var r = await new AcceptImportedSopCommandHandler(_w, _w, throwing, _w, TimeProvider.System)
            .HandleAsync(new AcceptImportedSopCommand(sop.SopId, "Pat"));
        Assert.Equal(SourceProblem.Unreadable, r.Problem);
        Assert.Equal(SopState.Imported, sop.State);
    }

    [Fact]
    public async Task HashingHappensBeforeTheWriteScopeOpens()
    {
        var (_, sop) = Imported();
        var catalog = new ScopeCheckingCatalog(_w);
        await new AcceptImportedSopCommandHandler(_w, _w, catalog, _w, TimeProvider.System)
            .HandleAsync(new AcceptImportedSopCommand(sop.SopId, "Pat"));
        Assert.Equal(0, catalog.ScopesOpenWhenHashed);
    }

    [Fact]
    public async Task SectionAcceptanceSkipsFlaggedAndFailingSops()
    {
        var (_, good) = Imported("Good", section: 5, catalogId: 1);
        var (_, flagged) = Imported("Flagged", section: 5, catalogId: 2);
        flagged.Flag(DateTime.UtcNow, "Pat");
        var (_, changed) = Imported("Changed", section: 5, catalogId: 3, fileHash: "different");
        var (_, elsewhere) = Imported("Elsewhere", section: 6, catalogId: 4);

        var r = await new AcceptImportedSopsInSectionCommandHandler(_w, _w, _w, _w, _w, TimeProvider.System)
            .HandleAsync(new AcceptImportedSopsInSectionCommand(5, false, "Pat"));

        Assert.Equal([good.SopId], r.Accepted);
        Assert.Equal([flagged.SopId], r.SkippedFlagged);
        Assert.Equal(changed.SopId, Assert.Single(r.NotAccepted).SopId);
        Assert.Equal((SopState.Official, SopState.Flagged, SopState.Imported, SopState.Imported),
            (good.State, flagged.State, changed.State, elsewhere.State));
        Assert.Equal(SourceProblem.Changed, changed.Exception);
    }

    [Fact]
    public async Task SavingAnOfficialSopRecordsAnOfficialVersion()
    {
        var (page, sop) = Imported();
        await Accept().HandleAsync(new AcceptImportedSopCommand(sop.SopId, "Pat"));

        var r = await Save().HandleAsync(new SaveSopPageCommand(page.PageId, page.SectionId, "Sterilization", "<p>new</p>", 1, false, "Sam"));

        Assert.Equal(SopOutcome.Ok, r.Outcome);
        var v = _w.Versions.Single(v => v.Number == 2);
        Assert.Equal((OfficialVersionReason.Edited, "Sam", "<p>new</p>"), (v.Reason, v.SavedBy, v.Html));
        Assert.Equal(v.OfficialVersionId, sop.OfficialVersionId);
    }

    [Fact]
    public async Task AMoveWithoutAContentChangeRecordsNoOfficialVersion()
    {
        var (page, sop) = Imported();
        await Accept().HandleAsync(new AcceptImportedSopCommand(sop.SopId, "Pat"));
        await Save().HandleAsync(new SaveSopPageCommand(page.PageId, 99, page.Title, page.Html, 1, false, "Sam"));
        Assert.Single(_w.Versions);
    }

    [Fact]
    public async Task AConflictWritesNothing()
    {
        var (page, sop) = Imported();
        await Accept().HandleAsync(new AcceptImportedSopCommand(sop.SopId, "Pat"));
        await Save().HandleAsync(new SaveSopPageCommand(page.PageId, page.SectionId, "T", "<p>a</p>", 1, false, "A"));

        var r = await Save().HandleAsync(new SaveSopPageCommand(page.PageId, page.SectionId, "T", "<p>b</p>", 1, false, "B"));

        Assert.Equal(SopOutcome.Conflict, r.Outcome);
        Assert.Equal("<p>a</p>", r.Page!.Html);   // what the other editor saved
        Assert.Equal(2, _w.Versions.Count);
    }

    [Fact]
    public async Task FlaggedWorkingCopiesSaveWithoutOfficialVersions()
    {
        var (page, sop) = Imported();
        await new FlagImportedSopCommandHandler(_w, _w, TimeProvider.System).HandleAsync(new FlagImportedSopCommand(sop.SopId, "Rev"));

        var r = await Save().HandleAsync(new SaveSopPageCommand(page.PageId, page.SectionId, page.Title, "<p>fixed</p>", 1, false, "Rev"));

        Assert.Equal(SopOutcome.Ok, r.Outcome);
        Assert.Equal(SopState.Flagged, sop.State);
        Assert.Empty(_w.Versions);
        Assert.Equal("<p>fixed</p>", _w.Pages[page.PageId].Html);
    }

    [Fact]
    public async Task ImportedRetiredAndPrePilotPagesCannotBeSavedOrRestored()
    {
        var (imported, _) = Imported("Imported");
        var prePilot = _w.AddPage("Trial page");
        var (retiredPage, retired) = Imported("Retired", catalogId: 9);
        retired.Retire(DateTime.UtcNow, "Pat");

        foreach (var (page, message) in new[] { (imported, SopMessages.WaitingForReview), (prePilot, SopMessages.PrePilot), (retiredPage, SopMessages.Retired) })
        {
            var save = await Save().HandleAsync(new SaveSopPageCommand(page.PageId, page.SectionId, page.Title, "<p>edit</p>", 1, true, "X"));
            Assert.Equal((SopOutcome.Refused, message), (save.Outcome, save.Message));
            var restore = await new RestoreSopVersionCommandHandler(_w, _w, TimeProvider.System)
                .HandleAsync(new RestoreSopVersionCommand(page.PageId, 1, "X"));
            Assert.Equal(SopOutcome.Refused, restore.Outcome);
            Assert.Equal("<p>x</p>", _w.Pages[page.PageId].Html);
        }
        Assert.Equal(0, _w.Notifications);
    }

    [Fact]
    public async Task RetiringAPrePilotPageRecordsItAndHidesThePage()
    {
        var page = _w.AddPage("Trial page");
        var r = await new RetireSopCommandHandler(_w, _w, TimeProvider.System).HandleAsync(new RetireSopCommand(page.PageId, "Pat"));

        Assert.Equal(SopOutcome.Ok, r.Outcome);
        var sop = Assert.Single(_w.Sops.Values);
        Assert.Equal((SopOrigin.PrePilot, SopState.Retired, "Pat"), (sop.Origin, sop.State, sop.RetiredBy));
        Assert.False(_w.Pages.ContainsKey(page.PageId));
    }

    [Fact]
    public async Task RetiringKeepsOfficialVersions()
    {
        var (page, sop) = Imported();
        await Accept().HandleAsync(new AcceptImportedSopCommand(sop.SopId, "Pat"));
        await new RetireSopCommandHandler(_w, _w, TimeProvider.System).HandleAsync(new RetireSopCommand(page.PageId, "Pat"));
        Assert.Equal(SopState.Retired, sop.State);
        Assert.Single(_w.Versions);
    }

    [Fact]
    public async Task ABinderOnlySopIsOfficialFromItsFirstSave()
    {
        var r = await new CreateBinderSopCommandHandler(_w, _w, TimeProvider.System)
            .HandleAsync(new CreateBinderSopCommand(3, "New SOP", "<p>new</p>", "Pat"));

        var sop = _w.Sops[r.SopId!.Value];
        Assert.Equal((SopOrigin.BinderOnly, SopState.Official), (sop.Origin, sop.State));
        var v = Assert.Single(_w.Versions);
        Assert.Equal((1, OfficialVersionReason.Created, "<p>new</p>"), (v.Number, v.Reason, v.Html));
    }

    [Fact]
    public async Task AFailedCreateLeavesNothingBehind()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => new CreateBinderSopCommandHandler(_w, _w, TimeProvider.System)
            .HandleAsync(new CreateBinderSopCommand(3, " ", "<p>new</p>", "Pat")));
        Assert.Empty(_w.Pages);
        Assert.Empty(_w.Sops);
        Assert.Equal(0, _w.Notifications);
    }

    [Fact]
    public async Task OnlyImportedOrFlaggedSopsCanBeFlagged()
    {
        var r = await new CreateBinderSopCommandHandler(_w, _w, TimeProvider.System)
            .HandleAsync(new CreateBinderSopCommand(null, "Official", "<p>o</p>", "Pat"));
        var flag = await new FlagImportedSopCommandHandler(_w, _w, TimeProvider.System).HandleAsync(new FlagImportedSopCommand(r.SopId!.Value, "Rev"));
        Assert.Equal(SopOutcome.Refused, flag.Outcome);
    }

    [Fact]
    public async Task AWordFileIsImportedOnce_BySource_NotByTitle()
    {
        var import = new ImportWordSopCommandHandler(_w, TimeProvider.System);
        ImportWordSopCommand Cmd(string path) => new(1, "Opening", "<p>x</p>", DateTime.UtcNow, path, null, Hash, 10, DateTime.UtcNow);

        Assert.Equal(SopOutcome.Ok, (await import.HandleAsync(Cmd("Dept/Opening.docx"))).Outcome);
        Assert.Equal(SopOutcome.Ok, (await import.HandleAsync(Cmd("Dept/Opening.docm"))).Outcome);   // same title, other file
        Assert.Equal(SopOutcome.Refused, (await import.HandleAsync(Cmd("dept/OPENING.docx"))).Outcome);   // same file
        Assert.Equal(2, _w.Sops.Count);
        Assert.Equal(2, _w.Pages.Count);
    }

    [Fact]
    public async Task ARecheckNeverOverwrites_AChangedImportIsFlagged_AChangedOfficialSopStaysOfficial()
    {
        var recheck = new RecheckWordSourceCommandHandler(_w, TimeProvider.System);
        var (waitingPage, waiting) = Imported("Waiting", catalogId: 7);
        var (_, official) = Imported("Official", catalogId: 8);
        Assert.Equal(SopOutcome.Ok, (await Accept().HandleAsync(new AcceptImportedSopCommand(official.SopId, "Pat"))).Outcome);

        Assert.Equal(WordSourceRecheck.Unchanged, await recheck.HandleAsync(new RecheckWordSourceCommand(waiting.SopId, Hash)));
        Assert.Equal((SopState.Imported, SourceProblem.None), (_w.Sops[waiting.SopId].State, _w.Sops[waiting.SopId].Exception));

        Assert.Equal(WordSourceRecheck.ChangedFlaggedForReview, await recheck.HandleAsync(new RecheckWordSourceCommand(waiting.SopId, "bbbb")));
        Assert.Equal((SopState.Flagged, SourceProblem.Changed), (_w.Sops[waiting.SopId].State, _w.Sops[waiting.SopId].Exception));
        Assert.Equal(waitingPage.Html, _w.Pages[waitingPage.PageId].Html);

        Assert.Equal(WordSourceRecheck.ChangedOfficialKept, await recheck.HandleAsync(new RecheckWordSourceCommand(official.SopId, "bbbb")));
        Assert.Equal((SopState.Official, SourceProblem.Changed), (_w.Sops[official.SopId].State, _w.Sops[official.SopId].Exception));
    }

    private sealed class ThrowingCatalog : ISourceFileCatalog
    {
        public Task<SourceFileHash> HashAsync(int catalogId, CancellationToken ct = default) => throw new IOException("share offline");
    }

    private sealed class ScopeCheckingCatalog(FakeSopWorld w) : ISourceFileCatalog
    {
        public int ScopesOpenWhenHashed { get; private set; } = -1;
        public Task<SourceFileHash> HashAsync(int catalogId, CancellationToken ct = default)
        {
            ScopesOpenWhenHashed = w.Scopes;
            return Task.FromResult(new SourceFileHash(SourceFileStatus.Found, Hash));
        }
    }
}
