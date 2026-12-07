using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Sop.Application.Abstractions;

namespace Sop.Infrastructure.Persistence;

/// <summary>Where the Binder database is. The Sop tables live in it.</summary>
public sealed record SopDatabaseOptions(string ConnectionString);

/// <summary>
/// Supplies the page store for a write scope, bound to the scope's connection and transaction.
/// Implemented by the host, which owns the Binder's page tables; this module never references it.
/// </summary>
public interface ISopPageStoreFactory
{
    /// <summary>The returned store must do all its work on <paramref name="connection"/> inside <paramref name="transaction"/>.</summary>
    ISopPageStore Create(DbConnection connection, DbTransaction transaction);
}

/// <summary>
/// One SQLite connection and one <c>BEGIN IMMEDIATE</c> transaction per scope. IMMEDIATE takes the
/// write lock up front, so two saves of the same page queue up instead of both reading the same
/// version: the second waits (busy timeout), then sees the first one's version and gets a
/// Conflict rather than a "database is busy" error.
/// </summary>
internal sealed class SopUnitOfWork(SopDatabaseOptions options, ISopPageStoreFactory pages) : ISopUnitOfWork
{
    /// <summary>How long a writer waits for another writer to finish.</summary>
    internal const int BusyTimeoutMs = 15000;

    public async Task<ISopWriteScope> BeginAsync(CancellationToken ct = default)
    {
        var connection = new SqliteConnection(options.ConnectionString);
        try
        {
            await connection.OpenAsync(ct);
            await using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = $"PRAGMA busy_timeout={BusyTimeoutMs}; PRAGMA foreign_keys=ON;";
                await pragma.ExecuteNonQueryAsync(ct);
            }
            var transaction = connection.BeginTransaction(deferred: false);   // BEGIN IMMEDIATE
            var sopDb = new SopDbContext(new DbContextOptionsBuilder<SopDbContext>().UseSqlite(connection).Options);
            await sopDb.Database.UseTransactionAsync(transaction, ct);
            return new Scope(connection, transaction, sopDb, pages.Create(connection, transaction));
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private sealed class Scope(SqliteConnection connection, SqliteTransaction transaction, SopDbContext sopDb, ISopPageStore pages)
        : ISopWriteScope
    {
        private bool _committed;

        public ISopPageStore Pages { get; } = pages;
        public ISopRepository Sops { get; } = new SopRepository(sopDb);

        public async Task CommitAsync(CancellationToken ct = default)
        {
            await transaction.CommitAsync(ct);
            _committed = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_committed)
            {
                try { await transaction.RollbackAsync(); } catch (InvalidOperationException) { } catch (SqliteException) { }
            }
            await sopDb.DisposeAsync();
            if (Pages is IAsyncDisposable d) await d.DisposeAsync();
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
