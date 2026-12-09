using System.Reflection;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// In-memory stand-ins for the Sop module's ports: no Blazor, EF Core, SQLite or folder sync
/// (the boundary test, spec §4.4). A scope works on copies and only publishes them on commit,
/// so an uncommitted scope changes nothing, as with the real transaction.
/// </summary>
internal sealed class FakeSopWorld : ISopUnitOfWork, ISopReader, ISopPageDirectory, ISourceFileCatalog, ISopNotifier
{
    public Dictionary<int, SopPage> Pages { get; } = [];
    public Dictionary<int, SopPageVersion> PageVersions { get; } = [];
    public Dictionary<int, int?> PageSections { get; } = [];
    public Dictionary<int, SopRecord> Sops { get; } = [];
    public List<OfficialVersion> Versions { get; } = [];
    public Dictionary<int, SourceFileHash> Files { get; } = [];
    public MigrationClosure? Closure { get; set; }
    public Dictionary<int, MigrationMember> Members { get; } = [];
    public List<SourceResolution> Resolutions { get; } = [];
    public List<ArchiveBatch> Batches { get; } = [];
    public int Notifications { get; private set; }
    public int Scopes { get; private set; }
    private int _nextId = 100;

    public int NextId() => ++_nextId;

    public static void SetId(object entity, string property, int id)
        => entity.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance)!.SetValue(entity, id);

    // ---- seeding ----

    public SopPage AddPage(string title, string html = "<p>x</p>", int? section = null, string module = "sop")
    {
        var page = new SopPage(NextId(), module, section, title, html, 1, DateTime.UtcNow, "Importer");
        Pages[page.PageId] = page;
        PageSections[page.PageId] = section;
        return page;
    }

    public SopRecord AddImported(SopPage page, string hash, int? catalogId)
    {
        var sop = SopRecord.ImportFromWord(page.PageId, $"Dept/{page.Title}.docx", catalogId, hash, 100, DateTime.UtcNow, DateTime.UtcNow);
        SetId(sop, nameof(SopRecord.SopId), NextId());
        Sops[sop.SopId] = sop;
        return sop;
    }

    // ---- ports ----

    public Task<ISopWriteScope> BeginAsync(CancellationToken ct = default)
    {
        Scopes++;
        return Task.FromResult<ISopWriteScope>(new Scope(this));
    }

    public Task SopPagesChangedAsync() { Notifications++; return Task.CompletedTask; }

    public Task<SourceFileHash> HashAsync(int catalogId, CancellationToken ct = default)
        => Task.FromResult(Files.GetValueOrDefault(catalogId) ?? SourceFileHash.Missing);

    public Task<IReadOnlyDictionary<int, SopPageFacts>> GetFactsAsync(IReadOnlyCollection<int> pageIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyDictionary<int, SopPageFacts>>(pageIds.Where(Pages.ContainsKey).Distinct()
            .ToDictionary(id => id, id => new SopPageFacts(id, Pages[id].Title, Pages[id].SectionId, Pages[id].SectionId?.ToString() ?? "", Pages[id].Version, false)));

    public Task<IReadOnlyList<SopRecord>> GetAllAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SopRecord>>(Sops.Values.ToList());
    public Task<IReadOnlyList<OfficialVersionStamp>> GetOfficialVersionStampsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<OfficialVersionStamp>>(Versions.OrderBy(v => v.SopId).ThenBy(v => v.Number)
            .Select(v => new OfficialVersionStamp(v.OfficialVersionId, v.SopId, v.Number, v.CreatedAt, v.SavedBy, v.Reason)).ToList());
    Task<MigrationClosure?> ISopReader.GetMigrationClosureAsync(CancellationToken ct) => Task.FromResult(Closure);
    public Task<IReadOnlyList<MigrationMember>> GetMigrationMembersAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<MigrationMember>>(Members.Values.ToList());
    public Task<IReadOnlyList<SourceResolution>> GetResolutionsAsync(int sopId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<SourceResolution>>(Resolutions.Where(r => r.SopId == sopId).ToList());
    public Task<IReadOnlyList<ArchiveBatch>> GetBatchesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ArchiveBatch>>(Batches.AsEnumerable().Reverse().ToList());
    Task<ArchiveBatch?> ISopReader.GetBatchAsync(int batchId, CancellationToken ct) => Task.FromResult(Batches.FirstOrDefault(b => b.ArchiveBatchId == batchId));

    public Task<IReadOnlyList<int>> GetPageIdsInSectionAsync(int sectionId, bool includeSubsections, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<int>>(PageSections.Where(p => p.Value == sectionId).Select(p => p.Key).ToList());

    Task<SopRecord?> ISopReader.GetByIdAsync(int sopId, CancellationToken ct) => Task.FromResult(Sops.GetValueOrDefault(sopId));
    Task<SopRecord?> ISopReader.GetByPageIdAsync(int pageId, CancellationToken ct) => Task.FromResult(Sops.Values.FirstOrDefault(s => s.PageId == pageId));
    Task<SopRecord?> ISopReader.GetBySourcePathAsync(string path, CancellationToken ct)
        => Task.FromResult(Sops.Values.FirstOrDefault(s => string.Equals(s.SourceRelativePath, path, StringComparison.OrdinalIgnoreCase)));
    public Task<IReadOnlyList<SopRecord>> GetByPageIdsAsync(IReadOnlyCollection<int> pageIds, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<SopRecord>>(Sops.Values.Where(s => pageIds.Contains(s.PageId)).ToList());
    public Task<IReadOnlyList<SopRecord>> GetBySourceCatalogIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<SopRecord>>(Sops.Values.Where(s => s.SourceCatalogId is int c && ids.Contains(c)).ToList());
    public Task<IReadOnlyList<SopRecord>> GetByStatesAsync(IReadOnlyCollection<SopState> states, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<SopRecord>>(Sops.Values.Where(s => states.Contains(s.State)).ToList());
    public Task<IReadOnlyList<OfficialVersion>> GetOfficialVersionsAsync(int sopId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<OfficialVersion>>(Versions.Where(v => v.SopId == sopId).OrderByDescending(v => v.Number).ToList());
    public Task<OfficialVersion?> GetOfficialVersionAsync(int id, CancellationToken ct = default)
        => Task.FromResult(Versions.FirstOrDefault(v => v.OfficialVersionId == id));

    /// <summary>Works on the world directly but undoes everything unless committed.</summary>
    private sealed class Scope : ISopWriteScope, ISopPageStore, ISopRepository
    {
        private readonly FakeSopWorld _w;
        private readonly Dictionary<int, SopPage> _pages;
        private readonly Dictionary<int, int?> _sections;
        private readonly Dictionary<int, SopRecord> _sops;
        private readonly int _versions;
        private readonly MigrationClosure? _closure;
        private readonly Dictionary<int, MigrationMember> _members;
        private readonly int _resolutions;
        private readonly int _batches;
        private readonly Dictionary<int, SopRecord> _sopSnapshots;
        private bool _committed;

        public Scope(FakeSopWorld w)
        {
            _w = w;
            _pages = new(w.Pages);
            _sections = new(w.PageSections);
            _sops = new(w.Sops);
            _versions = w.Versions.Count;
            _closure = w.Closure;
            _members = w.Members.ToDictionary(kv => kv.Key, kv => (MigrationMember)Clone(kv.Value));
            _resolutions = w.Resolutions.Count;
            _batches = w.Batches.Count;
            _sopSnapshots = w.Sops.ToDictionary(kv => kv.Key, kv => (SopRecord)Clone(kv.Value));
        }

        private static object Clone(object o) => typeof(object).GetMethod("MemberwiseClone", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(o, null)!;

        public ISopPageStore Pages => this;
        public ISopRepository Sops => this;

        public Task CommitAsync(CancellationToken ct = default) { _committed = true; return Task.CompletedTask; }

        public ValueTask DisposeAsync()
        {
            if (!_committed)
            {
                _w.Pages.Clear(); foreach (var kv in _pages) _w.Pages[kv.Key] = kv.Value;
                _w.PageSections.Clear(); foreach (var kv in _sections) _w.PageSections[kv.Key] = kv.Value;
                _w.Sops.Clear(); foreach (var kv in _sopSnapshots) _w.Sops[kv.Key] = kv.Value;
                _w.Versions.RemoveRange(_versions, _w.Versions.Count - _versions);
                _w.Closure = _closure;
                _w.Members.Clear(); foreach (var kv in _members) _w.Members[kv.Key] = kv.Value;
                _w.Resolutions.RemoveRange(_resolutions, _w.Resolutions.Count - _resolutions);
                _w.Batches.RemoveRange(_batches, _w.Batches.Count - _batches);
            }
            return ValueTask.CompletedTask;
        }

        // pages
        public Task<SopPage?> GetPageAsync(int pageId, CancellationToken ct = default) => Task.FromResult(_w.Pages.GetValueOrDefault(pageId));

        public Task<SopPage> CreatePageAsync(int? sectionId, string title, string html, string? savedBy, DateTime? createdAt = null, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Title is required.");
            var page = new SopPage(_w.NextId(), "sop", sectionId, title, html, 1, createdAt ?? DateTime.UtcNow, savedBy);
            _w.Pages[page.PageId] = page;
            _w.PageSections[page.PageId] = sectionId;
            return Task.FromResult(page);
        }

        public Task<PageSaveOutcome> SavePageAsync(int pageId, int? sectionId, string title, string html, int expectedVersion, bool overwrite, string? savedBy, CancellationToken ct = default)
        {
            if (!_w.Pages.TryGetValue(pageId, out var page)) return Task.FromResult(new PageSaveOutcome(PageSaveStatus.NotFound, null, false));
            if (page.Version != expectedVersion && !overwrite) return Task.FromResult(new PageSaveOutcome(PageSaveStatus.Conflict, page, false));
            var changed = page.Title != title || page.Html != html;
            if (changed)
            {
                var vid = _w.NextId();
                _w.PageVersions[vid] = new SopPageVersion(vid, pageId, page.Version, page.Title, page.Html);
            }
            if (!changed && page.SectionId == sectionId) return Task.FromResult(new PageSaveOutcome(PageSaveStatus.Saved, page, false));
            page = page with { Title = title, Html = html, SectionId = sectionId, Version = page.Version + 1, SavedBy = savedBy, UpdatedAt = DateTime.UtcNow };
            _w.Pages[pageId] = page;
            _w.PageSections[pageId] = sectionId;
            return Task.FromResult(new PageSaveOutcome(PageSaveStatus.Saved, page, changed));
        }

        public Task<SopPageVersion?> GetVersionAsync(int pageId, int versionId, CancellationToken ct = default)
            => Task.FromResult(_w.PageVersions.GetValueOrDefault(versionId) is { } v && v.PageId == pageId ? v : null);

        public Task<bool> DeletePageAsync(int pageId, CancellationToken ct = default)
        {
            var removed = _w.Pages.Remove(pageId);
            _w.PageSections.Remove(pageId);
            return Task.FromResult(removed);
        }

        // records
        public Task<SopRecord?> GetByIdAsync(int sopId, CancellationToken ct = default) => Task.FromResult(_w.Sops.GetValueOrDefault(sopId));
        public Task<SopRecord?> GetByPageIdAsync(int pageId, CancellationToken ct = default) => Task.FromResult(_w.Sops.Values.FirstOrDefault(s => s.PageId == pageId));
        public Task<SopRecord?> GetBySourcePathAsync(string path, CancellationToken ct = default)
            => Task.FromResult(_w.Sops.Values.FirstOrDefault(s => string.Equals(s.SourceRelativePath, path, StringComparison.OrdinalIgnoreCase)));

        public Task AddAsync(SopRecord sop, CancellationToken ct = default)
        {
            SetId(sop, nameof(SopRecord.SopId), _w.NextId());
            _w.Sops[sop.SopId] = sop;
            return Task.CompletedTask;
        }

        public Task UpdateAsync(SopRecord sop, CancellationToken ct = default) => Task.CompletedTask;

        public Task<int> NextOfficialNumberAsync(int sopId, CancellationToken ct = default)
            => Task.FromResult((_w.Versions.Where(v => v.SopId == sopId).Max(v => (int?)v.Number) ?? 0) + 1);

        public Task AddOfficialVersionAsync(OfficialVersion version, CancellationToken ct = default)
        {
            SetId(version, nameof(OfficialVersion.OfficialVersionId), _w.NextId());
            _w.Versions.Add(version);
            return Task.CompletedTask;
        }

        // migration
        public Task<MigrationClosure?> GetMigrationClosureAsync(CancellationToken ct = default) => Task.FromResult(_w.Closure);
        public Task AddMigrationClosureAsync(MigrationClosure closure, CancellationToken ct = default) { _w.Closure = closure; return Task.CompletedTask; }
        public Task<IReadOnlyList<SopRecord>> GetUnpublishedImportsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SopRecord>>(_w.Sops.Values.Where(s => s.Origin == SopOrigin.WordImport
                && s.State is SopState.Imported or SopState.Flagged or SopState.Reviewed).ToList());
        public Task<MigrationMember?> GetMigrationMemberAsync(int sopId, CancellationToken ct = default) => Task.FromResult(_w.Members.GetValueOrDefault(sopId));
        public Task AddMigrationMemberAsync(MigrationMember member, CancellationToken ct = default) { _w.Members[member.SopId] = member; return Task.CompletedTask; }

        public Task<SourceResolution?> GetResolutionByOperationAsync(string operationId, CancellationToken ct = default)
            => Task.FromResult(_w.Resolutions.FirstOrDefault(r => r.OperationId == operationId));
        public Task AddResolutionAsync(SourceResolution resolution, CancellationToken ct = default)
        {
            SetId(resolution, nameof(SourceResolution.SourceResolutionId), _w.NextId());
            _w.Resolutions.Add(resolution);
            return Task.CompletedTask;
        }

        public Task<ArchiveBatch?> GetBatchByRequestKeyAsync(string requestKey, CancellationToken ct = default)
            => Task.FromResult(_w.Batches.FirstOrDefault(b => b.RequestKey == requestKey));
        public Task<ArchiveBatch?> GetBatchAsync(int batchId, CancellationToken ct = default)
            => Task.FromResult(_w.Batches.FirstOrDefault(b => b.ArchiveBatchId == batchId));
        public Task<IReadOnlySet<int>> GetPendingArchiveSopIdsAsync(IReadOnlyCollection<int> sopIds, CancellationToken ct = default)
            => Task.FromResult<IReadOnlySet<int>>(_w.Batches.SelectMany(b => b.Entries)
                .Where(e => e.Status == ArchiveEntryStatus.Pending).Select(e => e.SopId).Where(sopIds.Contains).ToHashSet());
        public Task<ArchiveEntry?> GetPendingArchiveEntryAsync(int sopId, CancellationToken ct = default)
            => Task.FromResult(_w.Batches.SelectMany(b => b.Entries).FirstOrDefault(e => e.SopId == sopId && e.Status == ArchiveEntryStatus.Pending));
        public Task UpdateArchiveEntryAsync(ArchiveEntry entry, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddBatchAsync(ArchiveBatch batch, CancellationToken ct = default)
        {
            SetId(batch, nameof(ArchiveBatch.ArchiveBatchId), _w.NextId());
            foreach (var e in batch.Entries)
            {
                SetId(e, nameof(ArchiveEntry.ArchiveEntryId), _w.NextId());
                SetId(e, nameof(ArchiveEntry.ArchiveBatchId), batch.ArchiveBatchId);
            }
            _w.Batches.Add(batch);
            return Task.CompletedTask;
        }

        public Task UpdateBatchAsync(ArchiveBatch batch, CancellationToken ct = default) => Task.CompletedTask;
    }
}
