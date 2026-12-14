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

    // ---- the migration (D16, D17) ----

    /// <summary>The go-live marker, or null while the migration is open.</summary>
    Task<MigrationClosure?> GetMigrationClosureAsync(CancellationToken ct = default);
    Task AddMigrationClosureAsync(MigrationClosure closure, CancellationToken ct = default);

    /// <summary>Every imported SOP not yet published or excluded: Imported, Flagged and Reviewed.</summary>
    Task<IReadOnlyList<SopRecord>> GetUnpublishedImportsAsync(CancellationToken ct = default);

    Task<MigrationMember?> GetMigrationMemberAsync(int sopId, CancellationToken ct = default);
    Task AddMigrationMemberAsync(MigrationMember member, CancellationToken ct = default);

    // ---- changed originals after publish (§6.6) ----

    Task<SourceResolution?> GetResolutionByOperationAsync(string operationId, CancellationToken ct = default);
    Task AddResolutionAsync(SourceResolution resolution, CancellationToken ct = default);

    // ---- archive batches (§8.4) ----

    Task<ArchiveBatch?> GetBatchByRequestKeyAsync(string requestKey, CancellationToken ct = default);
    Task<ArchiveBatch?> GetBatchAsync(int batchId, CancellationToken ct = default);

    /// <summary>
    /// The SOPs among <paramref name="sopIds"/> with a pending archive entry. Superseded entries are
    /// history and do not count; verified ones are excluded by the SOP's own archived state.
    /// </summary>
    Task<IReadOnlySet<int>> GetPendingArchiveSopIdsAsync(IReadOnlyCollection<int> sopIds, CancellationToken ct = default);

    /// <summary>The SOP's pending archive entry (at most one, by the database), tracked for change; null when none.</summary>
    Task<ArchiveEntry?> GetPendingArchiveEntryAsync(int sopId, CancellationToken ct = default);

    /// <summary>Writes changes to a tracked archive entry.</summary>
    Task UpdateArchiveEntryAsync(ArchiveEntry entry, CancellationToken ct = default);

    Task AddBatchAsync(ArchiveBatch batch, CancellationToken ct = default);

    /// <summary>Writes changes to a tracked batch and its entries.</summary>
    Task UpdateBatchAsync(ArchiveBatch batch, CancellationToken ct = default);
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

    /// <summary>Every SOP record, for the migration screens and the report.</summary>
    Task<IReadOnlyList<SopRecord>> GetAllAsync(CancellationToken ct = default);

    /// <summary>Every official version's facts without its content, oldest first per SOP.</summary>
    Task<IReadOnlyList<OfficialVersionStamp>> GetOfficialVersionStampsAsync(CancellationToken ct = default);

    Task<MigrationClosure?> GetMigrationClosureAsync(CancellationToken ct = default);
    Task<IReadOnlyList<MigrationMember>> GetMigrationMembersAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SourceResolution>> GetResolutionsAsync(int sopId, CancellationToken ct = default);

    /// <summary>Newest first, with their entries.</summary>
    Task<IReadOnlyList<ArchiveBatch>> GetBatchesAsync(CancellationToken ct = default);
    Task<ArchiveBatch?> GetBatchAsync(int batchId, CancellationToken ct = default);
}

/// <summary>An official version's facts without its title and content (for the report).</summary>
public sealed record OfficialVersionStamp(
    int OfficialVersionId, int SopId, int Number, DateTime CreatedAt, string? SavedBy, OfficialVersionReason Reason);
