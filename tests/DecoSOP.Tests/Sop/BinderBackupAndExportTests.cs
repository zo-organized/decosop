using DecoSOP.Services.Backup;
using DecoSOP.Services.Library;
using Microsoft.Data.Sqlite;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using Sop.Application.Abstractions;
using Sop.Application.Commands.SaveSopPage;
using Sop.Application.Queries.GetArchiveBatch;
using Sop.Application.Queries.GetChangesSinceSwitch;
using Sop.Domain;
using Xunit;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// The verified Binder backup (Appendix A 4.18) on a real SQLite Binder, the Excel and CSV
/// downloads (4.14, 4.16), and the archive folder adapter's path rule.
/// </summary>
[Collection("binder backup")]
public sealed class BinderBackupAndExportTests : IDisposable
{
    private readonly SopBinder _b = new();

    public void Dispose() => _b.Dispose();

    private string BackupFolder => Path.Combine(_b.Dir, "backups");

    private BinderBackupRunner Runner(int keep = 3, Func<string, CancellationToken, Task<string?>>? verify = null, string? folder = null)
        => new(_b.OnlinePath, new BinderBackupOptions { Folder = folder ?? BackupFolder, Keep = keep }, [_b.Root, _b.DocsRoot], new StepClock(), verify);

    [Fact]
    public async Task ABackup_HoldsTheLatestEdits_AndRestoresWithTheOfficialHistory()
    {
        var (pageId, sopId) = await _b.OfficialAsync(html: "<p>v1</p>");
        var save = await _b.Save.HandleAsync(new SaveSopPageCommand(pageId, null, "Sterilization", "<p>edited</p>", 1, false, "Sam"));
        Assert.True(save.Succeeded);

        var result = await Runner().RunAsync();

        Assert.True(result.Succeeded, result.Message);
        Assert.False(File.Exists(result.BackupPath + BinderBackupRunner.StagingSuffix));
        // Restore: open the backup on its own and read the edited page and both official versions.
        await using var c = new SqliteConnection($"Data Source={result.BackupPath};Mode=ReadOnly;Pooling=False");
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT Html FROM Pages WHERE Id = {pageId}";
        Assert.Equal("<p>edited</p>", await cmd.ExecuteScalarAsync());
        cmd.CommandText = $"SELECT COUNT(*) FROM SopOfficialVersions WHERE SopId = {sopId}";
        Assert.Equal(2L, await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task AFailedCheck_KeepsTheLastGoodBackup_AndLeavesNoStagingFile()
    {
        var good = await Runner().RunAsync();
        Assert.True(good.Succeeded, good.Message);

        var failed = await Runner(keep: 1, verify: (_, _) => Task.FromResult<string?>("corrupt")).RunAsync();

        Assert.False(failed.Succeeded);
        Assert.True(File.Exists(good.BackupPath));
        Assert.Equal([good.BackupPath!], Directory.GetFiles(BackupFolder));
    }

    [Fact]
    public async Task OnlyTheNewestVerifiedBackupsAreKept_AndOtherFilesAreLeftAlone()
    {
        Directory.CreateDirectory(BackupFolder);
        var other = Path.Combine(BackupFolder, "notes.txt");
        await File.WriteAllTextAsync(other, "keep me");
        var runner = Runner(keep: 2);
        var made = new List<string>();
        for (var i = 0; i < 4; i++) made.Add((await runner.RunAsync()).BackupPath!);

        Assert.Equal(made.TakeLast(2).Order(), Directory.GetFiles(BackupFolder, "decosop-online-*.db").Order());
        Assert.True(File.Exists(other));
    }

    [Theory]
    [InlineData("root")]
    [InlineData("docs")]
    [InlineData("office")]
    [InlineData("relative")]
    public async Task ABackupFolderInsideTheSyncedFoldersOrTheOfficeBackup_IsRefused(string where)
    {
        var folder = where switch
        {
            "root" => Path.Combine(_b.Root, "backups"),
            "docs" => _b.DocsRoot,
            "office" => Path.Combine(BinderBackupOptions.OfficeBackupFolder, "binder"),
            _ => "backups",
        };
        var result = await Runner(folder: folder).RunAsync();
        Assert.False(result.Succeeded);
        Assert.False(Directory.Exists(Path.Combine(_b.Root, "backups")));
    }

    [Fact]
    public void TheExcelExport_HasTheSameRowsAsTheScreen_AsLiteralText()
    {
        var rows = new[]
        {
            new SopChangeRow(1, "=SUM(A1:A9)", "Surgery", ChangeKind.Edited, 3, 2, DateTime.UtcNow, null, null, null, "Surgery/x.docx", null),
            new SopChangeRow(2, "New one", "Front desk", ChangeKind.NewInBinder, 1, 1, DateTime.UtcNow, "Sam", null, null, null, null),
        };
        var bytes = SopExports.ChangesWorkbook(new ChangesSinceSwitch(DateTime.UtcNow, rows));

        using var book = new XSSFWorkbook(new MemoryStream(bytes));
        var sheet = book.GetSheetAt(0);
        Assert.Equal(SopExports.ChangeColumns, Enumerable.Range(0, SopExports.ChangeColumns.Length).Select(c => sheet.GetRow(0).GetCell(c).StringCellValue));
        for (var r = 0; r < rows.Length; r++)
        {
            var cells = SopExports.ChangeCells(rows[r]);
            for (var c = 0; c < cells.Count; c++)
            {
                var cell = sheet.GetRow(r + 1).GetCell(c);
                Assert.Equal(CellType.String, cell.CellType);
                Assert.Equal(cells[c], cell.StringCellValue);
            }
        }
        Assert.Equal("unknown", sheet.GetRow(1).GetCell(6).StringCellValue);
        Assert.Null(sheet.GetRow(3));
    }

    [Fact]
    public void TheManifestCsv_ListsExactlyTheBatch_WithSafeFields()
    {
        var manifest = new ArchiveManifest(7, "Surgery", DateTime.UtcNow, "Pat",
        [
            new ArchiveManifestRow(1, 10, "=cmd|' /C calc'!A0", "Surgery/A, B.docx", "aaaa", ArchiveEntryStatus.Pending, null, null, null, null),
            new ArchiveManifestRow(2, 11, "Plain", "Surgery/C.docx", "bbbb", ArchiveEntryStatus.Verified, "Archive/C.docx", ArchiveVerification.HashMatched, DateTime.UtcNow, "Pat"),
        ]);
        var lines = System.Text.Encoding.UTF8.GetString(SopExports.ManifestCsv(manifest)).TrimStart('﻿').Trim().Split("\r\n");

        Assert.Equal(3, lines.Length);
        Assert.Contains("'=cmd", lines[1]);
        Assert.Contains("\"Surgery/A, B.docx\"", lines[1]);
        Assert.Contains("Hash matched", lines[2]);
    }

    [Theory]
    [InlineData("Surgery/A.docx", true)]
    [InlineData("../outside.docx", false)]
    [InlineData("Surgery/../../outside.docx", false)]
    public void TheArchiveFolder_NeverResolvesAPathOutsideItsRoot(string relative, bool inside)
        => Assert.Equal(inside, ArchiveFolder.Inside(Path.Combine(_b.Dir, "archive"), relative) is not null);

    [Fact]
    public async Task TheSyncedFolderAdapter_ReportsUnreadableNotGone_WhenTheFolderCannotBeSeen()
    {
        var root = Path.Combine(_b.Dir, "synced");
        Assert.Equal(SourcePresence.Unreadable, ArchiveFolder.Presence(root, "Dept/A.docx"));   // root not there (offline, unmounted)
        Assert.Equal(SourcePresence.Unreadable, ArchiveFolder.Presence("", "Dept/A.docx"));
        Directory.CreateDirectory(Path.Combine(root, "Dept"));
        await File.WriteAllTextAsync(Path.Combine(root, "Dept", "A.docx"), "x");
        Assert.Equal(SourcePresence.Present, ArchiveFolder.Presence(root, "Dept/A.docx"));
        Assert.Equal(SourcePresence.Unreadable, ArchiveFolder.Presence(root, "../A.docx"));
        File.Delete(Path.Combine(root, "Dept", "A.docx"));
        Assert.Equal(SourcePresence.Absent, ArchiveFolder.Presence(root, "Dept/A.docx"));
        Assert.Equal(SourcePresence.Absent, ArchiveFolder.Presence(root, "Gone/B.docx"));
        Assert.Null(await new ArchiveFolder(() => root, archiveRoot: null).HashInArchiveAsync("Dept/A.docx"));   // no archive configured: unknown
    }

    /// <summary>Each call a second later, so successive backups get distinct names.</summary>
    private sealed class StepClock : TimeProvider
    {
        private static DateTimeOffset _now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now = _now.AddSeconds(1);
    }
}
