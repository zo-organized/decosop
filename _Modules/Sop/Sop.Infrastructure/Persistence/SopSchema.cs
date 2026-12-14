using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Sop.Infrastructure.Persistence;

/// <summary>
/// Creates the Sop tables in an existing Binder database (and a fresh one) without touching
/// anything else: EF's create script, made idempotent with IF NOT EXISTS; the columns added to
/// <c>SopRecords</c> after it first shipped; triggers that make official versions and source
/// resolutions immutable at the database level; and the unique source path of watched Word
/// imports. Safe to run on every start, by the app and the importer alike.
/// </summary>
public static partial class SopSchema
{
    /// <summary>Columns added to SopRecords by the migration and go-live release (PR 4, spec Appendix A).</summary>
    internal static readonly (string Column, string Type)[] AddedRecordColumns =
    [
        ("ConvertedHash", "TEXT NULL"),
        ("ReviewedHash", "TEXT NULL"),
        ("ReviewedPageVersion", "INTEGER NULL"),
        ("ReviewedAt", "TEXT NULL"),
        ("ReviewedBy", "TEXT NULL"),
        ("ReconciledHash", "TEXT NULL"),
        ("FlagReason", "TEXT NULL"),
        ("NotSopAt", "TEXT NULL"),
        ("NotSopBy", "TEXT NULL"),
        ("ArchiveBatch", "INTEGER NULL"),
    ];

    public const string WatchedSourceIndex = "UX_SopRecords_WatchedSource";

    /// <summary>At most one pending archive entry per SOP (archive verification plan, 4.15).</summary>
    public const string PendingArchiveEntryIndex = "UX_SopArchiveEntries_PendingSop";

    /// <summary>The first archive release's index: one entry per SOP, ever. Replaced by <see cref="PendingArchiveEntryIndex"/>.</summary>
    public const string LegacyArchiveEntryIndex = "IX_SopArchiveEntries_SopId";

    /// <summary>Columns added to SopArchiveEntries for superseded entries.</summary>
    internal static readonly (string Column, string Type)[] AddedEntryColumns =
    [
        ("SupersededAt", "TEXT NULL"),
        ("SupersededReason", "TEXT NULL"),
    ];

    public static async Task EnsureAsync(SopDbContext db, CancellationToken ct = default)
    {
        // Before anything is written: an archive table that already holds two pending entries for one SOP stops here.
        await PreflightPendingArchiveEntriesAsync(db, ct);

        // Not EnsureCreated: on an existing file it sees the Binder's tables and does nothing.
        var script = IfNotExists().Replace(db.Database.GenerateCreateScript(), "CREATE $1 IF NOT EXISTS ");
        await db.Database.ExecuteSqlRawAsync(script, ct);

        foreach (var (column, type) in AddedRecordColumns)
            await EnsureColumnAsync(db, SopDbContext.RecordsTable, column, type, ct);
        // Records made before ConvertedHash existed were converted from the bytes they were imported from.
        await db.Database.ExecuteSqlRawAsync(
            $"""UPDATE "{SopDbContext.RecordsTable}" SET "ConvertedHash" = "SourceHash" WHERE "ConvertedHash" IS NULL AND "SourceHash" IS NOT NULL;""", ct);

        await db.Database.ExecuteSqlRawAsync($"""
            CREATE TRIGGER IF NOT EXISTS "{SopDbContext.VersionsTable}_NoUpdate"
            BEFORE UPDATE ON "{SopDbContext.VersionsTable}"
            BEGIN SELECT RAISE(ABORT, 'Official SOP versions cannot be changed.'); END;
            CREATE TRIGGER IF NOT EXISTS "{SopDbContext.VersionsTable}_NoDelete"
            BEFORE DELETE ON "{SopDbContext.VersionsTable}"
            BEGIN SELECT RAISE(ABORT, 'Official SOP versions cannot be deleted.'); END;
            CREATE TRIGGER IF NOT EXISTS "{SopDbContext.ResolutionsTable}_NoUpdate"
            BEFORE UPDATE ON "{SopDbContext.ResolutionsTable}"
            BEGIN SELECT RAISE(ABORT, 'Source resolutions cannot be changed.'); END;
            CREATE TRIGGER IF NOT EXISTS "{SopDbContext.ResolutionsTable}_NoDelete"
            BEFORE DELETE ON "{SopDbContext.ResolutionsTable}"
            BEGIN SELECT RAISE(ABORT, 'Source resolutions cannot be deleted.'); END;
            """, ct);

        await EnsureWatchedSourceIndexAsync(db, ct);

        foreach (var (column, type) in AddedEntryColumns)
            await EnsureColumnAsync(db, SopDbContext.EntriesTable, column, type, ct);
        // The pending-only index replaces the first release's one-entry-ever index. The create script
        // above already made the new one (IF NOT EXISTS); the preflight guaranteed it could.
        await db.Database.ExecuteSqlRawAsync($"DROP INDEX IF EXISTS \"{LegacyArchiveEntryIndex}\";", ct);
    }

    /// <summary>
    /// An existing archive table with more than one pending entry for one SOP stops the upgrade with
    /// the SOPs listed. Nothing is chosen, changed or removed automatically: each is evidence.
    /// </summary>
    private static async Task PreflightPendingArchiveEntriesAsync(SopDbContext db, CancellationToken ct)
    {
        var conn = (SqliteConnection)db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) await conn.OpenAsync(ct);
        try
        {
            await using (var exists = conn.CreateCommand())
            {
                exists.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $t";
                exists.Parameters.AddWithValue("$t", SopDbContext.EntriesTable);
                if (Convert.ToInt64(await exists.ExecuteScalarAsync(ct)) == 0) return;
            }
            var duplicates = new List<string>();
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = $"SELECT \"SopId\", COUNT(*) FROM \"{SopDbContext.EntriesTable}\" WHERE \"Status\" = 'Pending' "
                                  + "GROUP BY \"SopId\" HAVING COUNT(*) > 1 ORDER BY 1;";
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct)) duplicates.Add($"SOP {reader.GetInt64(0)} ({reader.GetInt64(1)} pending entries)");
            }
            if (duplicates.Count > 0)
                throw new InvalidOperationException(
                    $"The Binder database has more than one pending archive entry for {duplicates.Count} SOP(s), so it was not upgraded. "
                    + "Nothing was changed or removed. Decide which entry stands for each: " + string.Join("; ", duplicates));
        }
        finally
        {
            if (!wasOpen) await conn.CloseAsync();
        }
    }

    /// <summary>
    /// One SOP per watched Word file (§6.7): a unique, case-insensitive index on the source path of
    /// imported records (uploads, "upload:&lt;file&gt;", are excluded). An older database that already
    /// holds two records for one path stops the upgrade with the paths listed; nothing is chosen
    /// or deleted automatically.
    /// </summary>
    private static async Task EnsureWatchedSourceIndexAsync(SopDbContext db, CancellationToken ct)
    {
        var conn = (SqliteConnection)db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) await conn.OpenAsync(ct);
        try
        {
            const string watched = "\"SourceRelativePath\" IS NOT NULL AND \"SourceRelativePath\" NOT LIKE 'upload:%'";
            var duplicates = new List<string>();
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = $"""
                    SELECT "SourceRelativePath" FROM "{SopDbContext.RecordsTable}" WHERE {watched}
                    GROUP BY "SourceRelativePath" COLLATE NOCASE HAVING COUNT(*) > 1 ORDER BY 1;
                    """;
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct)) duplicates.Add(reader.GetString(0));
            }
            if (duplicates.Count > 0)
                throw new InvalidOperationException(
                    $"The Binder database has more than one SOP record for {duplicates.Count} Word file(s), so it was not upgraded. "
                    + "Nothing was changed or removed. Decide which record to keep for each: " + string.Join("; ", duplicates));

            await using var create = conn.CreateCommand();
            create.CommandText = $"""
                CREATE UNIQUE INDEX IF NOT EXISTS "{WatchedSourceIndex}"
                ON "{SopDbContext.RecordsTable}" ("SourceRelativePath" COLLATE NOCASE) WHERE {watched};
                """;
            await create.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            if (!wasOpen) await conn.CloseAsync();
        }
    }

    /// <summary>ALTER TABLE … ADD COLUMN, only when the column is not there yet.</summary>
    private static async Task EnsureColumnAsync(SopDbContext db, string table, string column, string type, CancellationToken ct)
    {
        var conn = (SqliteConnection)db.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) await conn.OpenAsync(ct);
        try
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $col";
                cmd.Parameters.AddWithValue("$col", column);
                if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) > 0) return;
            }
            await using var alter = conn.CreateCommand();
            alter.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {type};";
            await alter.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            if (!wasOpen) await conn.CloseAsync();
        }
    }

    [GeneratedRegex(@"\bCREATE (TABLE|UNIQUE INDEX|INDEX) (?!IF NOT EXISTS)")]
    private static partial Regex IfNotExists();
}
