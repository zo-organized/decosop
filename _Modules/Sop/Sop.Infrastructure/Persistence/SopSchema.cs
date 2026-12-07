using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Sop.Infrastructure.Persistence;

/// <summary>
/// Creates the Sop tables in an existing Binder database (and a fresh one) without touching
/// anything else: EF's create script, made idempotent with IF NOT EXISTS, plus triggers that
/// make official versions immutable at the database level. Safe to run on every start.
/// </summary>
public static partial class SopSchema
{
    public static async Task EnsureAsync(SopDbContext db, CancellationToken ct = default)
    {
        // Not EnsureCreated: on an existing file it sees the Binder's tables and does nothing.
        var script = IfNotExists().Replace(db.Database.GenerateCreateScript(), "CREATE $1 IF NOT EXISTS ");
        await db.Database.ExecuteSqlRawAsync(script, ct);
        await db.Database.ExecuteSqlRawAsync($"""
            CREATE TRIGGER IF NOT EXISTS "{SopDbContext.VersionsTable}_NoUpdate"
            BEFORE UPDATE ON "{SopDbContext.VersionsTable}"
            BEGIN SELECT RAISE(ABORT, 'Official SOP versions cannot be changed.'); END;
            CREATE TRIGGER IF NOT EXISTS "{SopDbContext.VersionsTable}_NoDelete"
            BEFORE DELETE ON "{SopDbContext.VersionsTable}"
            BEGIN SELECT RAISE(ABORT, 'Official SOP versions cannot be deleted.'); END;
            """, ct);
    }

    [GeneratedRegex(@"\bCREATE (TABLE|UNIQUE INDEX|INDEX) (?!IF NOT EXISTS)")]
    private static partial Regex IfNotExists();
}
