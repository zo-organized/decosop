using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace DecoSOP.Tests;

/// <summary>
/// Regression tests for the catalog sync. The December 2026 failure: after a mass rename of
/// the SOP folders, every pass died on UNIQUE (CategoryId, Title) because a moved file was
/// written into a category whose title was still held by a row about to be deleted.
/// </summary>
public sealed class FolderReconcilerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"decosop-sync-{Guid.NewGuid():N}");
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"decosop-sync-{Guid.NewGuid():N}.db");

    public FolderReconcilerTests()
    {
        Directory.CreateDirectory(_root);
        using var db = NewDb();
        db.Database.EnsureCreated();   // v2.2.x creates its schema this way (Program.cs)
    }

    // ---------- the reported failure ----------

    [Fact]
    public async Task MoveIntoTitleHeldByDeletedFile_KeepsIdAndFavorite_NoSuffix()
    {
        Write("A/X.docx", 3);
        Write("B/X.pdf", 5);      // holds title "X" in B, and is about to be deleted
        Write("A/Y.docx", 7);
        await Sync();
        var moving = Row("A/X.docx");
        var stale = Row("B/X.pdf");
        await Favorite(moving.Id);
        await Favorite(stale.Id);

        Delete("B/X.pdf");
        Move("A/X.docx", "B/X.docx");
        Move("A/Y.docx", "C/Y.docx");   // a brand-new folder in the same pass, as in the renumbering
        var r = await Sync();

        Assert.Equal(2, Files().Count(f => f.Title is "X" or "Y"));
        var row = Assert.Single(Files(), f => f.Title == "X");
        Assert.Equal(moving.Id, row.Id);
        Assert.Equal("B/X.docx", row.StoredFileName);
        Assert.Equal("X", row.Title);
        Assert.Equal(CatId("B"), row.CategoryId);
        Assert.Equal(1, r.Removed);
        Assert.Equal([moving.Id], FavoriteIds());   // the deleted file's favorite went with it
        await AssertSecondPassChangesNothing();
    }

    [Fact]
    public async Task WholeFolderRename_KeepsEveryIdIncludingLookAlikes()
    {
        for (int i = 0; i < 25; i++) Write($"Old1/SOP {i:00}.docx", 100 + i);
        Write("Old1/Template.docx", 7);
        Write("Old2/Unique.docx", 9);
        Write("Old2/Template.docx", 7);   // same title + size in two folders: ambiguous on its own
        await Sync();
        var before = Files().ToDictionary(f => f.StoredFileName.Replace("Old1/", "New1/").Replace("Old2/", "New2/"), f => f.Id);

        Directory.Move(P("Old1"), P("New1"));
        Directory.Move(P("Old2"), P("New2"));
        var r = await Sync();

        Assert.Equal(0, r.Added);
        Assert.Equal(0, r.Removed);
        foreach (var f in Files()) Assert.Equal(before[f.StoredFileName], f.Id);
        Assert.DoesNotContain(Files(), f => f.Title.EndsWith(")"));
        Assert.DoesNotContain(Cats(), c => c.Name.StartsWith("Old"));   // old folders pruned
        await AssertSecondPassChangesNothing();
    }

    [Fact]
    public async Task TitleSwapBetweenTwoLiveFiles_KeepsIdsFavoritesAndTitles()
    {
        Write("A/X.pdf", 3);
        Write("B/X.docx", 5);
        await Sync();
        var pdf = Row("A/X.pdf");
        var docx = Row("B/X.docx");
        await Favorite(pdf.Id);

        Move("A/X.pdf", "B/X.pdf");
        Move("B/X.docx", "A/X.docx");
        await Sync();

        var newPdf = Row("B/X.pdf");
        var newDocx = Row("A/X.docx");
        Assert.Equal(pdf.Id, newPdf.Id);
        Assert.Equal(docx.Id, newDocx.Id);
        Assert.Equal(("X", CatId("B")), (newPdf.Title, newPdf.CategoryId));
        Assert.Equal(("X", CatId("A")), (newDocx.Title, newDocx.CategoryId));
        Assert.Equal([pdf.Id], FavoriteIds());
        await AssertSecondPassChangesNothing();
    }

    [Fact]
    public async Task RenameChain_ThroughOccupiedTitles_Succeeds()
    {
        Write("A/X.pdf", 3);
        Write("B/X.docx", 5);
        await Sync();
        var pdf = Row("A/X.pdf");
        var docx = Row("B/X.docx");

        Move("B/X.docx", "C/X.docx");   // B's X moves on...
        Move("A/X.pdf", "B/X.pdf");     // ...and A's X takes its place
        await Sync();

        Assert.Equal(pdf.Id, Row("B/X.pdf").Id);
        Assert.Equal(docx.Id, Row("C/X.docx").Id);
        Assert.DoesNotContain(Files(), f => f.Title != "X");
        await AssertSecondPassChangesNothing();
    }

    [Fact]
    public async Task OfficeDocuments_MoveIntoTitleHeldByDeletedFile_Succeeds()
    {
        // Same failure as above, on the table named in the office server's log.
        Write("A/X.docx", 3);
        Write("B/X.pdf", 5);
        Write("A/Y.docx", 7);
        await SyncDocs();
        int movingId;
        await using (var db = NewDb()) movingId = db.OfficeDocuments.Single(f => f.StoredFileName == "A/X.docx").Id;

        Delete("B/X.pdf");
        Move("A/X.docx", "B/X.docx");
        Move("A/Y.docx", "C/Y.docx");
        await SyncDocs();

        await using (var db = NewDb())
        {
            var row = db.OfficeDocuments.Single(f => f.Title == "X");
            Assert.Equal(movingId, row.Id);
            Assert.Equal("B/X.docx", row.StoredFileName);
            Assert.Equal(2, db.OfficeDocuments.Count());
        }
        var again = await SyncDocs();
        Assert.False(again.Changed);
    }

    [Fact]
    public async Task FolderRename_RowWithSuffixedTitle_KeepsIdAndFavorite()
    {
        Write("Checklist.docx", 3);           // root files land in "General"...
        Write("General/Checklist.docx", 4);   // ...so this one is listed as "Checklist (2)"
        await Sync();
        var suffixed = Row("General/Checklist.docx");
        Assert.Equal("Checklist (2)", suffixed.Title);
        await Favorite(suffixed.Id);

        Move("General/Checklist.docx", "Lists/Checklist.docx");
        await Sync();

        var row = Row("Lists/Checklist.docx");
        Assert.Equal(suffixed.Id, row.Id);
        Assert.Equal("Checklist", row.Title);   // no clash in its new folder
        Assert.Equal([suffixed.Id], FavoriteIds());
        await AssertSecondPassChangesNothing();
    }

    [Fact]
    public async Task FolderSplitAcrossDestinations_LookAlikeIsNotGuessed()
    {
        Write("A/a1.docx", 11);
        Write("A/a2.docx", 12);
        Write("A/a3.docx", 13);
        Write("A/T.docx", 7);
        Write("B/u.docx", 14);
        Write("B/T.docx", 7);     // same name + size as A/T.docx
        await Sync();
        var aT = Row("A/T.docx").Id;
        var bT = Row("B/T.docx").Id;

        // A is split: two files to X, one to Y. B is cleanly renamed to Z.
        Move("A/a1.docx", "X/a1.docx");
        Move("A/a2.docx", "Y/a2.docx");
        Move("A/a3.docx", "X/a3.docx");
        Move("A/T.docx", "X/T.docx");
        Move("B/u.docx", "Z/u.docx");
        Move("B/T.docx", "Z/T.docx");
        await Sync();

        Assert.Equal(bT, Row("Z/T.docx").Id);       // B -> Z is certain
        Assert.NotEqual(aT, Row("X/T.docx").Id);    // A's destination is not, so no guess
        await AssertSecondPassChangesNothing();
    }

    // ---------- case-only renames ----------

    [Fact]
    public async Task CaseOnlyFolderRename_RenamesCategoryInPlace()
    {
        Write("Folder/a.docx", 3);
        await Sync();
        var cat = Assert.Single(Cats());
        var file = Row("Folder/a.docx");
        await using (var db = NewDb())
        {
            db.UserPreferences.Add(new UserPreference { ClientId = "10.0.0.7", EntityType = nameof(SopCategory), EntityId = cat.Id, IsFavorited = true });
            await db.SaveChangesAsync();
        }

        RenameCaseOnly("Folder", "folder");
        await Sync();

        var after = Assert.Single(Cats());   // no empty "Folder" twin left behind
        Assert.Equal((cat.Id, "folder"), (after.Id, after.Name));
        Assert.Equal(file.Id, Row("folder/a.docx").Id);
        await using (var db = NewDb())
            Assert.Equal(cat.Id, db.UserPreferences.Single(p => p.EntityType == nameof(SopCategory)).EntityId);
        await AssertSecondPassChangesNothing();
    }

    [Fact]
    public async Task CaseOnlyFileRename_KeepsId()
    {
        Write("A/foo.docx", 3);
        await Sync();
        var id = Row("A/foo.docx").Id;

        RenameCaseOnly("A/foo.docx", "A/Foo.docx");
        await Sync();

        var row = Row("A/Foo.docx");
        Assert.Equal((id, "Foo"), (row.Id, row.Title));
        await AssertSecondPassChangesNothing();
    }

    [Fact]
    public async Task RootFilesBesideLowercaseGeneralFolder_IsStable()
    {
        Write("X.docx", 3);           // root files use the "General" category
        Write("general/Y.docx", 4);   // a real folder spelled differently
        await Sync();
        await AssertSecondPassChangesNothing();   // must not rename General <-> general every pass
    }

    // ---------- folder links ----------

    [Fact]
    public async Task JunctionLoop_IsNotFollowed()
    {
        Write("A/f.txt", 3);
        var link = P("A/loop");
        var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "cmd.exe", $"/c mklink /J \"{link}\" \"{P("A")}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        mk.WaitForExit();
        Assert.True(Directory.Exists(link), "test setup: junction was not created");

        var r = await Sync();

        Assert.Equal(1, r.Added);
        Assert.Equal("A/f.txt", Assert.Single(Files()).StoredFileName);
        Directory.Delete(link);   // remove the junction itself, not its target
    }

    // ---------- only delete what we could actually see ----------

    [Fact]
    public async Task Scanner_ListedFileWhoseExistenceCantBeConfirmed_IsProtected()
    {
        Write("A/One.docx", 3);
        await Sync();
        var id = Row("A/One.docx").Id;

        // The listing shows the file, but its metadata says "doesn't exist".
        var scan = FolderReconciler.ScanDisk(_root, readInfo: p =>
            p.EndsWith("One.docx", StringComparison.OrdinalIgnoreCase) ? new FileInfo(p + ".unconfirmed") : new FileInfo(p));
        Assert.Contains("A/One.docx", scan.UnknownFiles);
        Assert.DoesNotContain(scan.Files, f => f.StoredName == "A/One.docx");

        var r = await Sync(scan);
        Assert.Equal(0, r.Removed);
        Assert.Equal(id, Row("A/One.docx").Id);
    }

    [Fact]
    public async Task UnreadableFolder_KeepsItsEntriesAndCategory()
    {
        Write("A/One.docx", 3);
        Write("A/Sub/Two.docx", 4);
        Write("B/Three.docx", 5);
        await Sync();
        var before = Files().Select(f => f.Id).OrderBy(i => i).ToList();

        var scan = FolderReconciler.ScanDisk(_root);
        SimulateUnreadableFolder(scan, "A");
        var r = await Sync(scan);

        Assert.Equal(0, r.Removed);
        Assert.Equal(before, Files().Select(f => f.Id).OrderBy(i => i).ToList());
        Assert.Contains(Cats(), c => c.Name == "Sub");
    }

    [Fact]
    public async Task UnreadableFile_IsNotDeleted()
    {
        Write("A/One.docx", 3);
        await Sync();
        var id = Row("A/One.docx").Id;

        var scan = FolderReconciler.ScanDisk(_root);
        scan.Files.RemoveAll(f => f.StoredName == "A/One.docx");
        scan.UnknownFiles.Add("A/One.docx");
        var r = await Sync(scan);

        Assert.Equal(0, r.Removed);
        Assert.Equal(id, Row("A/One.docx").Id);
    }

    [Fact]
    public async Task UnreadableRoot_ChangesNothing()
    {
        Write("A/One.docx", 3);
        await Sync();

        var scan = new FolderReconciler.DiskScan();
        scan.FailedDirs.Add("");
        var r = await Sync(scan);

        Assert.False(r.Changed);
        Assert.Single(Files());
    }

    // ---------- suffixes only for real clashes ----------

    [Fact]
    public async Task GenuineDuplicateTitle_GetsSuffix()
    {
        Write("X.docx", 3);           // root files land in "General"
        Write("General/X.docx", 4);   // ...and so does this one
        await Sync();

        Assert.Equal(["X", "X (2)"], Files().Select(f => f.Title).OrderBy(t => t).ToList());
        await AssertSecondPassChangesNothing();
    }

    [Fact]
    public async Task NewFileWithTitleOfDeletedFile_GetsNoSuffix()
    {
        Write("A/X.docx", 3);
        await Sync();

        Delete("A/X.docx");
        Write("A/X.pdf", 8);   // different size: a new file, not a move
        await Sync();

        Assert.Equal("X", Assert.Single(Files()).Title);
    }

    // ---------- all or nothing ----------

    [Fact]
    public async Task FailedPass_LeavesCatalogExactlyAsItWas()
    {
        Write("A/X.docx", 3);
        Write("B/X.pdf", 5);
        await Sync();
        await Favorite(Row("B/X.pdf").Id);
        var before = Snapshot();
        var prefsBefore = FavoriteIds();

        Delete("B/X.pdf");
        Move("A/X.docx", "B/X.docx");
        Write("C/New.docx", 2);   // forces an insert; the interceptor fails that save

        await using (var db = NewDb(new FailOnInsert()))
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                FolderReconciler.ReconcileAsync<SopCategory, SopFile>(db, _root, nameof(SopCategory), nameof(SopFile)));

        Assert.Equal(before, Snapshot());
        Assert.Equal(prefsBefore, FavoriteIds());

        await Sync();   // and the next normal pass succeeds
        Assert.Equal(2, Files().Count);
    }

    [Fact]
    public async Task UnchangedFolder_SecondPassIsANoOp()
    {
        Write("A/One.docx", 3);
        Write("A/B/Two.docx", 4);
        Write("Root.docx", 5);
        var first = await Sync();
        Assert.Equal(3, first.Added);
        await AssertSecondPassChangesNothing();
    }

    // ---------- helpers ----------

    private async Task AssertSecondPassChangesNothing()
    {
        var before = Snapshot();
        var r = await Sync();
        Assert.False(r.Changed);
        Assert.Equal(before, Snapshot());
    }

    private string Snapshot() => string.Join("\n",
        Files().OrderBy(f => f.Id).Select(f => $"{f.Id}|{f.CategoryId}|{f.Title}|{f.StoredFileName}|{f.FileSize}"))
        + "\n--\n" + string.Join("\n", Cats().OrderBy(c => c.Id).Select(c => $"{c.Id}|{c.ParentId}|{c.Name}"));

    private static void SimulateUnreadableFolder(FolderReconciler.DiskScan scan, string dir)
    {
        scan.Files.RemoveAll(f => f.StoredName.StartsWith(dir + "/", StringComparison.OrdinalIgnoreCase));
        scan.DirChains.RemoveWhere(c => c == dir || c.StartsWith(dir + "/", StringComparison.OrdinalIgnoreCase));
        scan.FailedDirs.Add(dir);
    }

    private async Task<FolderReconciler.Result> Sync(FolderReconciler.DiskScan? scan = null)
    {
        await using var db = NewDb();
        return scan is null
            ? await FolderReconciler.ReconcileAsync<SopCategory, SopFile>(db, _root, nameof(SopCategory), nameof(SopFile))
            : await FolderReconciler.ReconcileAsync<SopCategory, SopFile>(db, scan, _root, nameof(SopCategory), nameof(SopFile));
    }

    private async Task<FolderReconciler.Result> SyncDocs()
    {
        await using var db = NewDb();
        return await FolderReconciler.ReconcileAsync<DocumentCategory, OfficeDocument>(
            db, _root, nameof(DocumentCategory), nameof(OfficeDocument));
    }

    private async Task Favorite(int fileId)
    {
        await using var db = NewDb();
        db.UserPreferences.Add(new UserPreference { ClientId = "10.0.0.7", EntityType = nameof(SopFile), EntityId = fileId, IsFavorited = true });
        await db.SaveChangesAsync();
    }

    private List<int> FavoriteIds()
    {
        using var db = NewDb();
        return db.UserPreferences.Where(p => p.EntityType == nameof(SopFile)).Select(p => p.EntityId).OrderBy(i => i).ToList();
    }

    private List<SopFile> Files() { using var db = NewDb(); return db.SopFiles.AsNoTracking().ToList(); }
    private List<SopCategory> Cats() { using var db = NewDb(); return db.SopCategories.AsNoTracking().ToList(); }
    private SopFile Row(string stored) => Assert.Single(Files(), f => f.StoredFileName == stored);
    private int CatId(string topLevelName) => Assert.Single(Cats(), c => c.Name == topLevelName && c.ParentId == null).Id;

    private string P(string rel) => Path.Combine(_root, rel.Replace('/', Path.DirectorySeparatorChar));
    private void Write(string rel, int bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(P(rel))!);
        File.WriteAllBytes(P(rel), new byte[bytes]);
    }
    private void Delete(string rel) => File.Delete(P(rel));
    private void RenameCaseOnly(string from, string to)
    {
        // Two steps: a direct case-only rename isn't reliable on Windows.
        var tmp = P(from) + ".renaming";
        if (Directory.Exists(P(from))) { Directory.Move(P(from), tmp); Directory.Move(tmp, P(to)); }
        else { File.Move(P(from), tmp); File.Move(tmp, P(to)); }
    }
    private void Move(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(P(to))!);
        File.Move(P(from), P(to));
    }

    private AppDbContext NewDb(params IInterceptor[] interceptors)
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath};Pooling=False")
            .AddInterceptors(interceptors).Options);

    private sealed class FailOnInsert : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<SopFile>().Any(e => e.State == EntityState.Added))
                throw new IOException("simulated failure");
            return base.SavingChangesAsync(eventData, result, ct);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
        try { File.Delete(_dbPath); } catch { }
    }
}
