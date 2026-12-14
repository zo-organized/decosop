using Microsoft.Data.Sqlite;

namespace DecoSOP.Services.Backup;

/// <summary>What one backup run did.</summary>
public sealed record BinderBackupResult(bool Succeeded, string? BackupPath, string Message, IReadOnlyList<string> Pruned);

/// <summary>
/// Makes one verified backup of the Binder database (decosop-online.db): the SQLite online backup
/// API copies a consistent snapshot (WAL contents included) to a staging file in the backup folder;
/// the copy is opened on its own and checked (integrity check, then the pages and their history
/// can be read); only then is it given its final name, and only then are older verified backups
/// beyond <see cref="BinderBackupOptions.Keep"/> removed. A failed run removes only its own staging
/// file, so the last good backup is always kept. One run at a time. Whatever goes wrong (a network
/// folder that is not there, an unusable setting), the answer is a failed result, never an exception.
/// </summary>
public sealed class BinderBackupRunner(
    string databasePath, BinderBackupOptions options, IReadOnlyList<string> excludedRoots, TimeProvider clock,
    Func<string, CancellationToken, Task<string?>>? verify = null)
{
    public const string Prefix = "decosop-online-";
    public const string StagingSuffix = ".partial";
    private static readonly SemaphoreSlim OneRun = new(1, 1);

    private readonly Func<string, CancellationToken, Task<string?>> _verify = verify ?? VerifyAsync;

    public async Task<BinderBackupResult> RunAsync(CancellationToken ct = default)
    {
        if (!await OneRun.WaitAsync(0, ct)) return Failed("Another backup is still running.");
        string? staging = null;
        try
        {
            if (DestinationProblem() is { } problem) return Failed(problem);
            if (!File.Exists(databasePath)) return Failed("The Binder database was not found.");
            Directory.CreateDirectory(options.Folder);
            var needed = new FileInfo(databasePath).Length * 2;
            if (FreeBytes(options.Folder) is { } free && free < needed)
                return Failed("There is not enough free space in the backup folder.");

            var stamp = clock.GetLocalNow().ToString("yyyyMMdd-HHmmss");
            var final = Path.Combine(options.Folder, $"{Prefix}{stamp}.db");
            staging = final + StagingSuffix;

            await using (var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
            await using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = staging, Pooling = false }.ToString()))
            {
                await source.OpenAsync(ct);
                await target.OpenAsync(ct);
                source.BackupDatabase(target);
                await using var single = target.CreateCommand();
                single.CommandText = "PRAGMA journal_mode=DELETE;";   // a single self-contained file
                await single.ExecuteNonQueryAsync(ct);
            }

            if (await _verify(staging, ct) is { } bad) return Failed($"The backup copy failed its check: {bad}");
            File.Move(staging, final);
            staging = null;
            return new(true, final, "Verified backup made.", Prune());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failed($"The backup failed: {ex.Message}");
        }
        finally
        {
            if (staging is not null) TryDelete(staging);
            OneRun.Release();
        }
    }

    /// <summary>Null when the folder is a safe place for backups; otherwise why not.</summary>
    public string? DestinationProblem()
    {
        if (string.IsNullOrWhiteSpace(options.Folder)) return "No backup folder is set (BinderBackup:Folder).";
        if (!Path.IsPathFullyQualified(options.Folder)) return "The backup folder must be a full path.";
        var folder = Normalize(options.Folder);
        foreach (var root in excludedRoots.Append(BinderBackupOptions.OfficeBackupFolder).Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            var r = Normalize(root);
            if (folder.StartsWith(r, StringComparison.OrdinalIgnoreCase) || r.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                return $"The backup folder must be outside {root}.";
        }
        if (options.Keep < 1) return "Keep at least one backup (BinderBackup:Keep).";
        return null;
    }

    /// <summary>Opens the copy on its own: integrity check, then pages, page history and official versions must read.</summary>
    public static async Task<string?> VerifyAsync(string path, CancellationToken ct)
    {
        await using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await c.OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check;";
        var integrity = (await cmd.ExecuteScalarAsync(ct))?.ToString();
        if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase)) return $"integrity check said {integrity}";
        foreach (var table in new[] { "Pages", "PageVersions" })
        {
            cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
            await cmd.ExecuteScalarAsync(ct);
        }
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='SopOfficialVersions'";
        if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) > 0)
        {
            cmd.CommandText = "SELECT COUNT(*) FROM SopOfficialVersions";
            await cmd.ExecuteScalarAsync(ct);
        }
        return null;
    }

    /// <summary>Removes the oldest verified backups beyond Keep. Never touches staging files or other files.</summary>
    private IReadOnlyList<string> Prune()
    {
        var verified = Directory.GetFiles(options.Folder, $"{Prefix}*.db")
            .Where(f => Path.GetFileName(f).Length == Prefix.Length + "yyyyMMdd-HHmmss.db".Length)
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
            .ToList();
        var removed = new List<string>();
        foreach (var old in verified.Skip(options.Keep))
            if (TryDelete(old)) removed.Add(old);
        return removed;
    }

    /// <summary>
    /// Free space for this user in a folder, on a local drive or a network share (<see cref="DriveInfo"/>
    /// refuses a \\server\share path). Null when Windows cannot say: the copy itself then decides.
    /// </summary>
    internal static long? FreeBytes(string folder)
        => GetDiskFreeSpaceEx(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar, out var free, out _, out _)
            ? (long)Math.Min(free, long.MaxValue) : null;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string directory, out ulong freeForUser, out ulong total, out ulong totalFree);

    private static BinderBackupResult Failed(string message) => new(false, null, message, []);

    private static bool TryDelete(string path)
    {
        try { File.Delete(path); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
}
