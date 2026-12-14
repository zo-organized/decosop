using System.IO.Compression;
using System.Text;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services;
using DecoSOP.Services.Library;
using DecoSOP.Services.Online;
using DecoSOP.Services.Users;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Sop.Application;
using Sop.Application.Abstractions;
using Sop.Application.Commands.CreateBinderSop;
using Sop.Application.Commands.FlagImportedSop;
using Sop.Application.Commands.ImportWordSop;
using Sop.Application.Commands.MarkNotSop;
using Sop.Application.Commands.MarkSopReviewed;
using Sop.Application.Commands.MarkSopsReviewedInSection;
using Sop.Application.Commands.PublishHeldBackSop;
using Sop.Application.Commands.PublishReviewedSops;
using Sop.Application.Commands.RecheckWordSource;
using Sop.Domain;
using Sop.Application.Commands.RestoreSopVersion;
using Sop.Application.Commands.RetireSop;
using Sop.Application.Commands.SaveSopPage;
using Sop.Application.Queries;
using Sop.Application.Queries.GetOfficialCopies;
using Sop.Application.Queries.GetSopsForPages;
using Sop.Application.Queries.GetSopsForSources;
using DecoSOP.Components.Library;
using Library.Application.Queries.GetItemDestinations;
using Library.Application.Queries.GetSectionContents;
using Library.Application.Queries.GetSectionTree;
using SopDi = Sop.Infrastructure.DependencyInjection;

namespace DecoSOP.Tests.Sop;

/// <summary>
/// A real Binder database and file catalog in a temp folder, with the Sop module wired as the
/// app wires it (minus DI). Everything runs on real SQLite.
/// </summary>
internal sealed class SopBinder : IDisposable
{
    public const string MachineIp = "10.0.0.7";

    public string Dir { get; } = Path.Combine(Path.GetTempPath(), $"decosop-sop-{Guid.NewGuid():N}");
    public string OnlinePath => Path.Combine(Dir, "decosop-online.db");
    public string CatalogPath => Path.Combine(Dir, "decosop.db");
    public string Root => Path.Combine(Dir, "SOPs");
    public string Cs => BinderDatabase.ConnectionString(OnlinePath);

    public ISopUnitOfWork Uow { get; }
    public ISopReader Reader { get; }
    public Notifier Notify { get; } = new();

    /// <summary>The app-wide "something changed" signal that list services in a circuit listen to.</summary>
    public SyncNotificationService Sync { get; } = new();
    public ISourceFileCatalog Catalog { get; set; }
    public OnlineFactory Online { get; }
    public CatalogFactory CatalogDb { get; }

    public SopBinder(bool upgrade = true)
    {
        Directory.CreateDirectory(Root);
        Online = new OnlineFactory(OnlinePath);
        CatalogDb = new CatalogFactory(CatalogPath);
        using (var db = CatalogDb.CreateDbContext()) SchemaUpgrader.EnsureTablesAsync(db).GetAwaiter().GetResult();
        if (upgrade) BinderDatabase.UpgradeAsync(OnlinePath).GetAwaiter().GetResult();
        Uow = SopDi.CreateUnitOfWork(Cs, new BinderSopPageStoreFactory());
        Reader = SopDi.CreateReader(Cs);
        Catalog = new CatalogSourceFiles(CatalogDb, () => Root);
    }

    // ---- handlers, wired like the app ----
    public SaveSopPageCommandHandler Save => new(Uow, Notify, TimeProvider.System);
    public RestoreSopVersionCommandHandler Restore => new(Uow, Notify, TimeProvider.System);
    public RetireSopCommandHandler Retire => new(Uow, Notify, TimeProvider.System);
    public CreateBinderSopCommandHandler Create => new(Uow, Notify, TimeProvider.System);
    public FlagImportedSopCommandHandler Flag => new(Uow, Notify, TimeProvider.System);
    public ImportWordSopCommandHandler Import => new(Uow, TimeProvider.System);
    public MarkSopReviewedCommandHandler MarkReviewed => new(Uow, Reader, Catalog, TimeProvider.System);
    public MarkSopsReviewedInSectionCommandHandler MarkSectionReviewed => new(Uow, Reader, PageDirectory, Catalog, TimeProvider.System);
    public MarkNotSopCommandHandler NotSop => new(Uow, Notify, TimeProvider.System);
    public PublishReviewedSopsCommandHandler Publish => new(Uow, Reader, Catalog, Notify, TimeProvider.System);
    public PublishHeldBackSopCommandHandler PublishHeldBack => new(Uow, Reader, Catalog, Notify, TimeProvider.System);
    public global::Sop.Application.Commands.ReimportHeldBackSop.ReimportHeldBackSopCommandHandler Reimport => new(Uow, Reader,
        new CatalogWordConverter(new CatalogSourceFiles(CatalogDb, () => Root), Microsoft.Extensions.Logging.Abstractions.NullLogger<CatalogWordConverter>.Instance), Notify, TimeProvider.System);
    public RecheckWordSourceCommandHandler Recheck => new(Uow, TimeProvider.System);
    public BinderSopPageDirectory PageDirectory => new(Online);
    public global::Sop.Application.Commands.PrepareArchiveBatch.PrepareArchiveBatchCommandHandler PrepareArchive => new(Uow, Reader, Catalog, TimeProvider.System);
    public global::Sop.Application.Commands.ConfirmArchiveBatch.ConfirmArchiveBatchCommandHandler ConfirmArchive(IArchiveLocations archive) => new(Uow, Reader, archive, TimeProvider.System);
    public global::Sop.Application.Commands.IncorporateSourceChange.IncorporateSourceChangeCommandHandler Incorporate => new(Uow, Reader, Catalog, Notify, TimeProvider.System);
    public global::Sop.Application.Commands.DeclineSourceChange.DeclineSourceChangeCommandHandler Decline => new(Uow, Reader, Catalog, TimeProvider.System);
    public GetSopsForPagesQueryHandler SopsForPages => new(Reader);
    public global::Sop.Application.Queries.GetReviewImports.GetReviewImportsQueryHandler ReviewImports => new(Reader, PageDirectory);
    public OfficialCopyLookup Lookup => new(new GetOfficialCopiesQueryHandler(Reader), SopsForPages);
    public OnlineBinderService Binder => new(Online, new SyncNotificationService());

    // ---- the Library module, wired like the app ----
    public string DocsRoot => Path.Combine(Dir, "Docs");
    public SopStandingsReader Standings => new(SopsForPages, new GetSopsForSourcesQueryHandler(Reader),
        new global::Sop.Application.Queries.GetRetiredSops.GetRetiredSopsQueryHandler(Reader));
    public CatalogLibrary LibraryCatalog => new(CatalogDb);
    public BinderLibrarySections LibraryBinder => new(Online);
    public GetSectionTreeQueryHandler SectionTree => new(LibraryCatalog, LibraryBinder);
    public GetSectionContentsQueryHandler SectionContents => new(LibraryCatalog, LibraryBinder, Standings);
    public GetItemDestinationsQueryHandler Destinations => new(Standings);
    public global::Library.Application.Queries.GetRetiredItems.GetRetiredItemsQueryHandler RetiredItems => new(Standings);
    public RetiredSopCheck RetiredCheck => new(Destinations, RetiredItems);
    public SearchHitLinks HitLinks => new(Destinations, Links, RetiredCheck);
    public LibraryLinks Links => new(new OfficeLinkSettings(null, Root, null, DocsRoot));

    public ClientIdentityService Identity(int? userId = null)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(MachineIp);
        if (userId is int id) http.Request.Headers.Cookie = $"{ClientIdentityService.UserCookie}={id}";
        return new ClientIdentityService(new HttpContextAccessor { HttpContext = http });
    }

    public LibraryPageWriter Writer()
    {
        var identity = Identity();
        return new LibraryPageWriter(Binder, Create, Save, Restore, Retire, SopsForPages,
            new CurrentProfile(new AppUserService(CatalogDb, identity), identity));
    }

    /// <summary>The list service exactly as a browser circuit gets it.</summary>
    public UserListService Lists(ClientIdentityService identity)
    {
        var db = CatalogDb.CreateDbContext();
        var prefs = new UserPreferenceService(db, identity);
        var cache = new DataCacheService(new SopFileService(db), new DocumentService(db), prefs, db);
        return new UserListService(CatalogDb, Online, prefs, cache, identity, new ContextMenuState(), Destinations, Links, RetiredItems, Sync);
    }

    // ---- seeding ----

    /// <summary>An Imported SOP whose (fake) Word original hashes to <paramref name="hash"/>.</summary>
    public async Task<SopResult> ImportAsync(string title, string html = "<p>Imported</p>", int? catalogId = 1, string hash = "abc", int? sectionId = null)
        => await Import.HandleAsync(new ImportWordSopCommand(sectionId, title, html, DateTime.UtcNow,
            $"Dept/{title}.docx", catalogId, hash, 10, DateTime.UtcNow));

    /// <summary>An Official SOP (imported, reviewed and published), seeded without go-live. Returns (pageId, sopId).</summary>
    public async Task<(int PageId, int SopId)> OfficialAsync(string title = "Sterilization", string html = "<p>v1</p>", int catalogId = 1)
    {
        var imported = await ImportAsync(title, html, catalogId, "abc");
        await SeedPublishedAsync(imported.SopId!.Value);
        return (imported.Page!.PageId, imported.SopId!.Value);
    }

    /// <summary>Marks the SOP reviewed through the real command, as Review imports does: the page version and Word fingerprint on screen.</summary>
    public async Task<SopResult> ReviewAsync(int sopId, string by = "Pat")
    {
        var sop = (await Reader.GetByIdAsync(sopId))!;
        return await MarkReviewed.HandleAsync(new MarkSopReviewedCommand(sopId, (await PageAsync(sop.PageId)).Version, sop.CurrentConvertedHash!, by));
    }

    /// <summary>
    /// The go-live Publish through the real command: <paramref name="publish"/> as the go/no-go
    /// screen showed them, every other unpublished import held back.
    /// </summary>
    public async Task<PublishResult> GoLiveAsync(params int[] publish)
    {
        var waiting = await Reader.GetByStatesAsync([SopState.Imported, SopState.Flagged, SopState.Reviewed]);
        var items = waiting.Where(s => publish.Contains(s.SopId))
            .Select(s => new PublishItem(s.SopId, s.ReviewedHash ?? "", s.ReviewedPageVersion ?? 0)).ToList();
        return await Publish.HandleAsync(new PublishReviewedSopsCommand(Guid.NewGuid().ToString("N"), items,
            waiting.Where(s => !publish.Contains(s.SopId)).Select(s => s.SopId).ToList(), "Jennifer"));
    }

    /// <summary>
    /// Test seeding only: marks an imported SOP reviewed against its converted hash and publishes
    /// it with official version 1, as the go-live Publish does for one SOP, but without hashing a
    /// file and without closing the migration (so a test can make several SOPs official).
    /// </summary>
    public async Task SeedPublishedAsync(int sopId, string by = "Pat")
    {
        await using var scope = await Uow.BeginAsync();
        var sop = (await scope.Sops.GetByIdAsync(sopId))!;
        var page = (await scope.Pages.GetPageAsync(sop.PageId))!;
        var now = DateTime.UtcNow;
        sop.MarkReviewed(sop.CurrentConvertedHash!, page.Version, now, by);
        sop.Publish(now, by);
        await scope.Sops.UpdateAsync(sop);
        var version = OfficialVersion.Record(sop, await scope.Sops.NextOfficialNumberAsync(sop.SopId), page.Version,
            page.Title, page.Html, now, page.SavedBy, by, OfficialVersionReason.Accepted);
        await scope.Sops.AddOfficialVersionAsync(version);
        sop.PointToOfficialVersion(version);
        await scope.Sops.UpdateAsync(sop);
        await scope.CommitAsync();
    }

    public async Task<OnlinePage> PageAsync(int id)
    {
        await using var db = Online.CreateDbContext();
        return await db.Pages.AsNoTracking().SingleAsync(p => p.Id == id);
    }

    public async Task<int> CountAsync(string table, string where = "1=1")
    {
        await using var c = new SqliteConnection(Cs);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\" WHERE {where}";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    public async Task ExecAsync(string sql, string? cs = null)
    {
        await using var c = new SqliteConnection(cs ?? Cs);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>Runs the real folder sync over <see cref="Root"/>.</summary>
    public async Task<FolderReconciler.Result> SyncAsync()
    {
        await using var db = CatalogDb.CreateDbContext();
        return await FolderReconciler.ReconcileAsync<SopCategory, SopFile>(db, Root, nameof(SopCategory), nameof(SopFile));
    }

    /// <summary>Runs the real folder sync over <see cref="DocsRoot"/> (the Docs catalog).</summary>
    public async Task<FolderReconciler.Result> SyncDocsAsync()
    {
        await using var db = CatalogDb.CreateDbContext();
        return await FolderReconciler.ReconcileAsync<DocumentCategory, OfficeDocument>(db, DocsRoot, nameof(DocumentCategory), nameof(OfficeDocument));
    }

    public async Task<SopFile> CatalogFileAsync(string relPath)
    {
        await using var db = CatalogDb.CreateDbContext();
        return await db.SopFiles.AsNoTracking().SingleAsync(f => f.StoredFileName == relPath);
    }

    /// <summary>A small real .docx (one paragraph per line), enough for the importer's converter.</summary>
    public static byte[] Docx(params string[] paragraphs)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Entry(string name, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            Entry("[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
            Entry("_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
            var body = string.Concat(paragraphs.Select(p => $"<w:p><w:r><w:t>{System.Security.SecurityElement.Escape(p)}</w:t></w:r></w:p>"));
            Entry("word/document.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>{body}</w:body></w:document>""");
        }
        return ms.ToArray();
    }

    public void Dispose()
    {
        // Only this binder's pools. ClearAllPools would also close the pooled connections of tests
        // running in parallel; when a WAL database loses its last connection SQLite removes its
        // -wal/-shm files, racing that test's next open ("disk I/O error" on Windows).
        foreach (var path in new[] { OnlinePath, CatalogPath })
        foreach (var cs in new[] { $"Data Source={path}", $"Data Source={path};Mode=ReadOnly" })
            SqliteConnection.ClearPool(new SqliteConnection(cs));
        try { Directory.Delete(Dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public sealed class Notifier : ISopNotifier
    {
        public int Count;
        public Task SopPagesChangedAsync() { Interlocked.Increment(ref Count); return Task.CompletedTask; }
    }

    public sealed class FixedCatalog(SourceFileHash hash) : ISourceFileCatalog
    {
        public Task<SourceFileHash> HashAsync(int catalogId, CancellationToken ct = default) => Task.FromResult(hash);
    }

    public sealed class OnlineFactory(string path) : IDbContextFactory<OnlineDbContext>
    {
        public OnlineDbContext CreateDbContext()
            => new(new DbContextOptionsBuilder<OnlineDbContext>().UseSqlite($"Data Source={path}").Options);
    }

    public sealed class CatalogFactory(string path) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext()
            => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={path}").Options);
    }
}
