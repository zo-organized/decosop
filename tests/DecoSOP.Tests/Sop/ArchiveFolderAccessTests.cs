using System.Security.AccessControl;
using System.Security.Principal;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using Sop.Application.Abstractions;
using Sop.Application.Commands.ConfirmArchiveBatch;
using Sop.Application.Commands.PrepareArchiveBatch;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// The real archive adapter on real folders, with the real commands on a real SQLite Binder
/// (archive verification plan, 4.17). Uncertain file access keeps the same entry pending, with no
/// <c>ArchivedAt</c>, even when the archive copy matches; a genuinely gone original confirms once.
/// Folder access is really denied to the test's own Windows identity, and restored afterwards.
/// </summary>
public sealed class ArchiveFolderAccessTests : IDisposable
{
    private const string Original = "Dept/Sub/Inner/A.docx";
    private readonly SopBinder _b = new();

    public void Dispose() => _b.Dispose();

    private string Full(string root, string rel) => Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
    private string ArchiveRoot => Path.Combine(_b.Dir, "Archive");

    /// <summary>
    /// Two ways the intermediate folder <c>Dept/Sub</c> can be inaccessible under a readable root:
    /// <list type="bullet">
    /// <item><b>denied</b>: the test identity is really denied listing it (precondition checked);</item>
    /// <item><b>unreachable</b>: it is a link whose target is offline, so a plain existence check below
    /// it says "not there" (the false negative the old adapter took as "the original is gone").</item>
    /// </list>
    /// </summary>
    [Theory]
    [InlineData("denied")]
    [InlineData("unreachable")]
    public async Task AnInaccessibleIntermediateFolder_KeepsTheEntryPending_EvenWithAMatchingCopy_AndAGoneOriginalConfirmsOnce(string how)
    {
        if (!OperatingSystem.IsWindows()) return;   // CI runs on windows-latest

        var (sop, batchId, entryId, bytes) = await LiveAndBatchedAsync();
        var adapter = new ArchiveFolder(() => _b.Root, ArchiveRoot);
        var confirm = _b.ConfirmArchive(adapter);
        var move = new ConfirmArchiveBatchCommand(batchId, [new ArchiveMove(entryId, "Dept/A.docx")], "Pat");

        // The original is still there: refused.
        await WriteArchiveCopyAsync(bytes);
        Assert.Equal(SourcePresence.Present, ArchiveFolder.Presence(_b.Root, Original));
        Assert.False((await confirm.HandleAsync(move)).Moves[0].Verified);

        var sub = Full(_b.Root, "Dept/Sub");
        using (Inaccessible(how, sub))
        {
            Assert.True(Directory.EnumerateFileSystemEntries(_b.Root).Any());   // the root itself is readable
            if (how == "denied")
                Assert.Throws<UnauthorizedAccessException>(() => Directory.EnumerateFileSystemEntries(sub).ToList());
            else
            {
                Assert.False(Directory.Exists(Full(_b.Root, "Dept/Sub/Inner")));   // what the old adapter read as "gone"
                Assert.False(File.Exists(Full(_b.Root, Original)));
            }

            Assert.Equal(SourcePresence.Unreadable, ArchiveFolder.Presence(_b.Root, Original));
            var r = await confirm.HandleAsync(move);
            Assert.False(r.Moves[0].Verified);
            Assert.Contains("cannot be read", r.Moves[0].Reason);
            await AssertPendingAsync(sop.SopId, batchId);
        }

        // Positive control: the original is genuinely gone (its folders too), the copy matches. Same batch, same entry.
        if (Directory.Exists(sub)) Directory.Delete(sub, recursive: true);
        Assert.Equal(SourcePresence.Absent, ArchiveFolder.Presence(_b.Root, Original));
        Assert.True((await confirm.HandleAsync(move)).Moves[0].Verified);
        var archived = (await _b.Reader.GetByIdAsync(sop.SopId))!;
        Assert.Equal(("Dept/A.docx", (int?)batchId, SopState.Official), (archived.ArchivedPath, archived.ArchiveBatch, archived.State));
        var at = archived.ArchivedAt;
        Assert.NotNull(at);

        // A repeat counts once.
        Assert.True((await confirm.HandleAsync(move)).Moves[0].Verified);
        Assert.Equal(at, (await _b.Reader.GetByIdAsync(sop.SopId))!.ArchivedAt);
        Assert.Equal(1, await _b.CountAsync("SopArchiveEntries", "Status = 'Verified'"));
        Assert.Equal(1, await _b.CountAsync("SopArchiveBatches"));
    }

    /// <summary>Makes <paramref name="folder"/> inaccessible until disposed.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private IDisposable Inaccessible(string how, string folder) => how switch
    {
        "denied" => DeniedFolder.Deny(folder),
        _ => OfflineLink.Replace(folder, Path.Combine(_b.Dir, "offline-target")),
    };

    [Fact]
    public async Task AnInaccessibleArchiveFolder_OrTheWrongBytes_KeepTheEntryPending()
    {
        if (!OperatingSystem.IsWindows()) return;

        var (sop, batchId, entryId, bytes) = await LiveAndBatchedAsync();
        File.Delete(Full(_b.Root, Original));   // the original is gone
        var confirm = _b.ConfirmArchive(new ArchiveFolder(() => _b.Root, ArchiveRoot));
        var move = new ConfirmArchiveBatchCommand(batchId, [new ArchiveMove(entryId, "Dept/A.docx")], "Pat");

        await WriteArchiveCopyAsync([.. bytes, 0]);
        Assert.Contains("not the reviewed", (await confirm.HandleAsync(move)).Moves[0].Reason);

        await WriteArchiveCopyAsync(bytes);
        using (DeniedFolder.Deny(Full(ArchiveRoot, "Dept")))
        {
            var r = await confirm.HandleAsync(move);
            Assert.False(r.Moves[0].Verified);
            Assert.Contains("archive folder cannot be read", r.Moves[0].Reason);
        }
        await AssertPendingAsync(sop.SopId, batchId);
        Assert.True((await confirm.HandleAsync(move)).Moves[0].Verified);   // retry of the same entry
    }

    // ---- helpers ----

    private async Task<(SopRecord Sop, int BatchId, int EntryId, byte[] Bytes)> LiveAndBatchedAsync()
    {
        var bytes = SopBinder.Docx("Scrub in", "Gown up");
        Directory.CreateDirectory(Path.GetDirectoryName(Full(_b.Root, Original))!);
        await File.WriteAllBytesAsync(Full(_b.Root, Original), bytes);
        await _b.SyncAsync();
        Assert.Equal(0, await WordImporter.RunAsync(["import-online", _b.Root, "--sop-root", _b.Root, "--db", _b.OnlinePath, "--catalog-db", _b.CatalogPath]));
        var sop = (await _b.Reader.GetBySourcePathAsync(Original))!;
        Assert.True((await _b.ReviewAsync(sop.SopId)).Succeeded);
        Assert.Equal(global::Sop.Application.Commands.PublishReviewedSops.PublishOutcome.Published, (await _b.GoLiveAsync(sop.SopId)).Outcome);

        var prepared = await _b.PrepareArchive.HandleAsync(new PrepareArchiveBatchCommand("Dept", null, "k1", "Pat"));
        Assert.NotNull(prepared.BatchId);
        var batch = (await _b.Reader.GetBatchAsync(prepared.BatchId!.Value))!;
        return (sop, batch.ArchiveBatchId, batch.Entries.Single().ArchiveEntryId, bytes);
    }

    private async Task WriteArchiveCopyAsync(byte[] bytes)
    {
        Directory.CreateDirectory(Full(ArchiveRoot, "Dept"));
        await File.WriteAllBytesAsync(Full(ArchiveRoot, "Dept/A.docx"), bytes);
    }

    private async Task AssertPendingAsync(int sopId, int batchId)
    {
        var sop = (await _b.Reader.GetByIdAsync(sopId))!;
        Assert.Null(sop.ArchivedAt);
        Assert.Null(sop.ArchivedPath);
        Assert.Equal(SopState.Official, sop.State);   // staff keep reading the official Binder page
        Assert.Equal(ArchiveEntryStatus.Pending, (await _b.Reader.GetBatchAsync(batchId))!.Entries.Single().Status);
        Assert.Equal(1, await _b.CountAsync("SopArchiveBatches"));   // retried on the same batch, no new one
    }

    /// <summary>
    /// Replaces a folder by a junction to a copy elsewhere, then takes the copy away: the junction
    /// stays in its parent's listing but leads nowhere, like a location that went offline. Disposing
    /// removes the junction (only the link), leaving the folder genuinely gone.
    /// </summary>
    private sealed class OfflineLink(string link) : IDisposable
    {
        public static OfflineLink Replace(string folder, string target)
        {
            Directory.Move(folder, target);
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                       "cmd.exe", $"/c mklink /J \"{folder}\" \"{target}\"") { CreateNoWindow = true, UseShellExecute = false })!)
                p.WaitForExit();
            Assert.True(Directory.Exists(folder), "test setup: junction was not created");
            Directory.Delete(target, recursive: true);   // the target goes offline
            return new OfflineLink(folder);
        }

        public void Dispose() { if (Directory.Exists(link) || File.Exists(link) || new DirectoryInfo(link).LinkTarget is not null) Directory.Delete(link); }
    }

    /// <summary>
    /// Denies the current Windows identity listing and reading a folder and everything below it,
    /// until disposed. The rule is set on each folder and file explicitly: with "bypass traverse
    /// checking" (granted to everyone by default) a deny on the top folder alone still lets a
    /// process open what is below it by its full path.
    /// </summary>
    private sealed class DeniedFolder : IDisposable
    {
        private readonly List<FileSystemInfo> _items;
        private readonly FileSystemAccessRule _rule;

        private DeniedFolder(List<FileSystemInfo> items, FileSystemAccessRule rule) { _items = items; _rule = rule; }

        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        public static DeniedFolder Deny(string path)
        {
            var top = new DirectoryInfo(path);
            var items = top.EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Prepend(top).ToList();
            // Not ReadPermissions/ChangePermissions: the owner keeps those, so teardown can restore access.
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,
                FileSystemRights.ListDirectory | FileSystemRights.ReadAttributes | FileSystemRights.ReadExtendedAttributes | FileSystemRights.Traverse,
                AccessControlType.Deny);
            // Deepest first, so each item is still reachable while it is being denied.
            foreach (var item in Enumerable.Reverse(items)) Change(item, rule, add: true);
            return new DeniedFolder(items, rule);
        }

        public void Dispose()
        {
            if (!OperatingSystem.IsWindows()) return;
            foreach (var item in _items) Change(item, _rule, add: false);   // top first, then what is below
        }

        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        private static void Change(FileSystemInfo item, FileSystemAccessRule rule, bool add)
        {
            if (item is DirectoryInfo dir)
            {
                var security = dir.GetAccessControl();
                if (add) security.AddAccessRule(rule); else security.RemoveAccessRuleSpecific(rule);
                dir.SetAccessControl(security);
            }
            else if (item is FileInfo file)
            {
                var security = file.GetAccessControl();
                if (add) security.AddAccessRule(rule); else security.RemoveAccessRuleSpecific(rule);
                file.SetAccessControl(security);
            }
        }
    }
}
