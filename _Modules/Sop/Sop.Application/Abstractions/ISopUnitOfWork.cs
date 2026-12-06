using Sop.Domain;

namespace Sop.Application.Abstractions;

/// <summary>
/// Opens one write transaction over the Binder database: page writes and SOP records commit
/// together or not at all (spec §4.3, §6.3). Writers are serialised, so the version check made
/// inside a scope cannot be overtaken by another save. Keep scopes short: do file I/O first.
/// </summary>
public interface ISopUnitOfWork
{
    Task<ISopWriteScope> BeginAsync(CancellationToken ct = default);
}

/// <summary>Disposing without <see cref="CommitAsync"/> rolls everything back.</summary>
public interface ISopWriteScope : IAsyncDisposable
{
    ISopPageStore Pages { get; }
    ISopRepository Sops { get; }
    Task CommitAsync(CancellationToken ct = default);
}

/// <summary>SOP records and official versions inside a write scope. Writes are flushed immediately.</summary>
public interface ISopRepository
{
    Task<SopRecord?> GetByIdAsync(int sopId, CancellationToken ct = default);
    Task<SopRecord?> GetByPageIdAsync(int pageId, CancellationToken ct = default);

    /// <summary>The SOP imported from this Word file (path under the SOP root, case-insensitive).</summary>
    Task<SopRecord?> GetBySourcePathAsync(string sourceRelativePath, CancellationToken ct = default);

    /// <summary>Adds the record and assigns its ID.</summary>
    Task AddAsync(SopRecord sop, CancellationToken ct = default);

    /// <summary>Writes changes to tracked records.</summary>
    Task UpdateAsync(SopRecord sop, CancellationToken ct = default);

    /// <summary>The number the next official version of this SOP gets (1 for the first).</summary>
    Task<int> NextOfficialNumberAsync(int sopId, CancellationToken ct = default);

    /// <summary>Adds the version and assigns its ID. Versions are never changed afterwards.</summary>
    Task AddOfficialVersionAsync(OfficialVersion version, CancellationToken ct = default);
}

/// <summary>Reads for queries; no transaction.</summary>
public interface ISopReader
{
    Task<SopRecord?> GetByIdAsync(int sopId, CancellationToken ct = default);
    Task<SopRecord?> GetByPageIdAsync(int pageId, CancellationToken ct = default);
    Task<SopRecord?> GetBySourcePathAsync(string sourceRelativePath, CancellationToken ct = default);
    Task<IReadOnlyList<SopRecord>> GetByPageIdsAsync(IReadOnlyCollection<int> pageIds, CancellationToken ct = default);
    Task<IReadOnlyList<SopRecord>> GetBySourceCatalogIdsAsync(IReadOnlyCollection<int> catalogIds, CancellationToken ct = default);
    Task<IReadOnlyList<SopRecord>> GetByStatesAsync(IReadOnlyCollection<SopState> states, CancellationToken ct = default);

    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<OfficialVersion>> GetOfficialVersionsAsync(int sopId, CancellationToken ct = default);

    Task<OfficialVersion?> GetOfficialVersionAsync(int officialVersionId, CancellationToken ct = default);
}
