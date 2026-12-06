using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DecoSOP.Data;

/// <summary>
/// Brings a Binder database (decosop-online.db) up to this version's schema, whether it is new
/// or years old. The app runs it at start-up and the importer runs it before importing, so both
/// upgrade an existing file the same way:
///   1. missing Binder tables (SchemaUpgrader: EF's create script with IF NOT EXISTS);
///   2. missing Binder columns — SchemaUpgrader never adds columns, so each one is listed here;
///   3. the Sop module's tables and their triggers;
///   4. WAL journal mode.
/// Every step is idempotent: running it again changes nothing.
/// </summary>
public static class BinderDatabase
{
    /// <summary>Columns added to existing Binder tables after they first shipped: (table, column, SQL type).</summary>
    internal static readonly (string Table, string Column, string Type)[] AddedColumns =
    [
        ("Pages", "SavedBy", "TEXT NULL"),          // PR 1 of the DecoLibrary pilot (spec §6.4)
        ("PageVersions", "SavedBy", "TEXT NULL"),
    ];

    public static string ConnectionString(string dbPath) => $"Data Source={dbPath}";

    public static async Task UpgradeAsync(string dbPath, CancellationToken ct = default)
    {
        var cs = ConnectionString(dbPath);
        await using (var db = new OnlineDbContext(new DbContextOptionsBuilder<OnlineDbContext>().UseSqlite(cs).Options))
        {
            await SchemaUpgrader.EnsureTablesAsync(db, ct);
            foreach (var (table, column, type) in AddedColumns)
                await EnsureColumnAsync(db, table, column, type, ct);
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
        }
        await Sop.Infrastructure.DependencyInjection.EnsureSchemaAsync(cs, ct);
    }

    /// <summary>ALTER TABLE … ADD COLUMN, only when the column is not there yet.</summary>
    internal static async Task<bool> EnsureColumnAsync(DbContext db, string table, string column, string type, CancellationToken ct = default)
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
                if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct)) > 0) return false;
            }
            await using (var alter = conn.CreateCommand())
            {
                alter.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {type};";
                await alter.ExecuteNonQueryAsync(ct);
            }
            return true;
        }
        finally
        {
            if (!wasOpen) await conn.CloseAsync();
        }
    }
}
