using DecoSOP.Components;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services;
using DecoSOP.Services.Extraction;
using DecoSOP.Services.Online;
using DecoSOP.Services.Search;
using Microsoft.EntityFrameworkCore;
using Sop.Infrastructure;

// Each module's local-uploads fallback folder (used when no SyncRoot is configured).
SopFileService.FallbackDirName = "sop-uploads";
DocumentService.FallbackDirName = "doc-uploads";

// Diagnostic mode: run the text-extraction pipeline over a folder and report coverage by file
// type, without starting the web host. Used to validate the search index against a real corpus.
//   DecoSOP.exe extract-report [folder] [maxFilesPerType]
if (args.Length > 0 && args[0].Equals("extract-report", StringComparison.OrdinalIgnoreCase))
{
    SopFileService.DataDirectory = AppContext.BaseDirectory;
    return await ExtractionReport.RunAsync(args);
}

// One-off migration: bring a folder of Word protocols into the ONLINE binder.
//   DecoSOP.exe import-online "<folder>" [--module sop|doc] [--db <path>] [--dry-run]
if (args.Length > 0 && args[0].Equals("import-online", StringComparison.OrdinalIgnoreCase))
    return await WordImporter.RunAsync(args);

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseWindowsService();

// Read port from port.config if it exists (written by installer), otherwise default to 5098
var port = "5098";
var portConfigPath = Path.Combine(AppContext.BaseDirectory, "port.config");
if (File.Exists(portConfigPath))
{
    foreach (var line in File.ReadAllLines(portConfigPath))
    {
        if (line.StartsWith("PORT=", StringComparison.OrdinalIgnoreCase))
        {
            var value = line["PORT=".Length..].Trim();
            if (int.TryParse(value, out var p) && p > 0 && p <= 65535)
                port = value;
            break;
        }
    }
}
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Compress dynamic responses (the initial rendered HTML document + file-download/preview API).
// Static assets (blazor JS/framework, wwwroot) are already served pre-compressed by MapStaticAssets.
builder.Services.AddResponseCompression(o =>
{
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
});

// In development, use the project root; in production (Windows Service), the exe directory.
var dataDir = builder.Environment.IsDevelopment()
    ? builder.Environment.ContentRootPath
    : AppContext.BaseDirectory;
var dbPath = Path.Combine(dataDir, "decosop.db");
DocumentService.DataDirectory = dataDir;
SopFileService.DataDirectory = dataDir;

// Folder-sync: point each module at its watched folder (OneDrive-synced / network share / local).
builder.Services.Configure<FolderSyncOptions>(builder.Configuration.GetSection("FolderSync"));
var folderSync = builder.Configuration.GetSection("FolderSync").Get<FolderSyncOptions>() ?? new FolderSyncOptions();
if (folderSync.Enabled)
{
    if (!string.IsNullOrWhiteSpace(folderSync.Sop.Root)) SopFileService.SyncRoot = folderSync.Sop.Root;
    if (!string.IsNullOrWhiteSpace(folderSync.Doc.Root)) DocumentService.SyncRoot = folderSync.Doc.Root;
    SopFileService.OpenBase = folderSync.Sop.OpenBase;
    DocumentService.OpenBase = folderSync.Doc.OpenBase;
}

// Shared interceptor enables WAL + a busy_timeout on every SQLite connection so concurrent
// reads/writes (user circuits + the folder-sync background writer) don't hit "database is locked".
var sqlitePragmas = new DecoSOP.Data.SqlitePragmaInterceptor();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite($"Data Source={dbPath}").AddInterceptors(sqlitePragmas));
builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseSqlite($"Data Source={dbPath}").AddInterceptors(sqlitePragmas), ServiceLifetime.Scoped);

// ONLINE binder: pages written in the app. Its own database file — see OnlineDbContext for why.
var onlineDbPath = Path.Combine(dataDir, "decosop-online.db");
builder.Services.AddDbContextFactory<OnlineDbContext>(options =>
    options.UseSqlite($"Data Source={onlineDbPath}").AddInterceptors(sqlitePragmas));
builder.Services.AddSingleton<OnlineBinderService>();

// SOP module (DecoLibrary pilot): its tables live in the Binder database so a page save and its
// official version commit together. The host supplies the ports the module asks for.
builder.Services.AddSopModule(DecoSOP.Data.BinderDatabase.ConnectionString(onlineDbPath));
builder.Services.AddSingleton<Sop.Infrastructure.Persistence.ISopPageStoreFactory, DecoSOP.Services.Library.BinderSopPageStoreFactory>();
builder.Services.AddSingleton<Sop.Application.Abstractions.ISopPageDirectory, DecoSOP.Services.Library.BinderSopPageDirectory>();
builder.Services.AddSingleton<Sop.Application.Abstractions.ISopNotifier, DecoSOP.Services.Library.SopNotifier>();
builder.Services.AddScoped<DecoSOP.Services.Library.CatalogSourceFiles>();
builder.Services.AddScoped<Sop.Application.Abstractions.ISourceFileCatalog>(sp => sp.GetRequiredService<DecoSOP.Services.Library.CatalogSourceFiles>());
builder.Services.AddScoped<DecoSOP.Services.Library.WordRevisionPreview>();
builder.Services.AddScoped<Sop.Application.Abstractions.IWordSourceConverter, DecoSOP.Services.Library.CatalogWordConverter>();
builder.Services.AddSingleton<Sop.Application.Abstractions.IArchiveLocations, DecoSOP.Services.Library.ArchiveFolder>();
builder.Services.AddScoped<DecoSOP.Services.Library.CurrentProfile>();
builder.Services.AddScoped<DecoSOP.Services.Library.LibraryPageWriter>();
builder.Services.AddScoped<DecoSOP.Services.Library.OfficialCopyLookup>();

// The Library module (spec §7): section tree, section contents and item destinations. Its
// handlers only read; the host supplies the catalog, Binder and SOP-state adapters.
foreach (var (service, implementation) in Library.Application.DependencyInjection.Handlers)
    builder.Services.AddScoped(service, implementation);
builder.Services.AddScoped<Library.Application.Abstractions.ILibraryCatalog, DecoSOP.Services.Library.CatalogLibrary>();
builder.Services.AddScoped<Library.Application.Abstractions.IBinderSections, DecoSOP.Services.Library.BinderLibrarySections>();
builder.Services.AddScoped<Library.Application.Abstractions.ISopStandings, DecoSOP.Services.Library.SopStandingsReader>();
builder.Services.AddScoped<Library.Application.Abstractions.ILibraryFolders, DecoSOP.Services.Library.CatalogFolders>();
builder.Services.AddSingleton<Library.Application.Abstractions.IFilePreviews, DecoSOP.Services.Library.FilePreviewSupport>();
builder.Services.AddSingleton(_ => new DecoSOP.Components.Library.LibraryLinks(new DecoSOP.Components.Library.OfficeLinkSettings(
    SopFileService.OpenBase, SopFileService.SyncRoot ?? Path.Combine(SopFileService.DataDirectory, SopFileService.FallbackDirName),
    DocumentService.OpenBase, DocumentService.SyncRoot ?? Path.Combine(DocumentService.DataDirectory, DocumentService.FallbackDirName))));
builder.Services.AddScoped<DecoSOP.Components.Library.LibrarySelection>();
builder.Services.AddScoped<DecoSOP.Components.Library.IFolderLooks, DecoSOP.Components.Library.FolderLooks>();
builder.Services.AddScoped<DecoSOP.Components.Library.SectionTreeViewModel>();
builder.Services.AddScoped<DecoSOP.Components.Library.SectionContentsViewModel>();
builder.Services.AddScoped<DecoSOP.Components.Library.EditorContentReader>();
builder.Services.AddScoped<DecoSOP.Components.Library.NewSubfolderViewModel>();
builder.Services.AddTransient<DecoSOP.Components.Library.FileReadingViewModel>();
builder.Services.AddScoped<DecoSOP.Components.Library.ListPanelViewModel>();
builder.Services.AddScoped<DecoSOP.Components.Library.SearchHitLinks>();
builder.Services.AddScoped<DecoSOP.Components.Library.RetiredSopCheck>();
builder.Services.AddScoped<DecoSOP.Components.Library.FolderSections>();
builder.Services.AddScoped<DecoSOP.Components.Library.SidebarViewModel>();
builder.Services.AddTransient<DecoSOP.Components.SopWorkflow.ReviewImportsViewModel>();
builder.Services.AddTransient<DecoSOP.Components.SopWorkflow.GoLiveViewModel>();
builder.Services.AddTransient<DecoSOP.Components.SopWorkflow.SopExceptionsViewModel>();
builder.Services.AddTransient<DecoSOP.Components.SopWorkflow.SourceChangeViewModel>();
builder.Services.AddTransient<DecoSOP.Components.SopWorkflow.ChangesReportViewModel>();
builder.Services.AddTransient<DecoSOP.Components.SopWorkflow.ArchiveViewModel>();

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ClientIdentityService>();
builder.Services.AddScoped<UserPreferenceService>();
builder.Services.AddScoped<SopFileService>();
builder.Services.AddScoped<DocumentService>();
builder.Services.AddScoped<DataCacheService>();
builder.Services.AddScoped<ContextMenuState>();
builder.Services.AddScoped<DecoSOP.Services.Users.AppUserService>();
builder.Services.AddScoped<DecoSOP.Services.Users.UserListService>();
builder.Services.AddScoped<DecoSOP.Services.DatabaseMaintenanceService>();
builder.Services.AddScoped<DecoSOP.Components.Layout.LayoutState>();

// Content search: text extraction. Extractors are stateless, so they're singletons.
builder.Services.AddSingleton<ITextExtractor, PlainTextExtractor>();
builder.Services.AddSingleton<ITextExtractor, PdfTextExtractor>();
builder.Services.AddSingleton<ITextExtractor, OpenXmlWordExtractor>();
builder.Services.AddSingleton<ITextExtractor, SpreadsheetExtractor>();
builder.Services.AddSingleton<ITextExtractor, LibreOfficeTextExtractor>();
builder.Services.AddSingleton<TextExtractionService>();

// Content search: the index itself lives in its own SQLite file next to decosop.db. It is
// entirely derived data — delete it and it rebuilds — so it stays out of the DB export and
// away from the main database's single writer.
var searchDbPath = Path.Combine(dataDir, "decosop-search.db");
builder.Services.AddSingleton(sp => new SearchDb(searchDbPath, sp.GetRequiredService<ILogger<SearchDb>>()));
builder.Services.AddSingleton<SearchIndexService>();
builder.Services.AddSingleton<SearchIndexBackgroundService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SearchIndexBackgroundService>());
builder.Services.AddSingleton<UpdateService>();
builder.Services.AddSingleton<SyncNotificationService>();
builder.Services.AddSingleton<FolderSyncBackgroundService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<FolderSyncBackgroundService>());

// Automatic verified Binder backup (spec §8.1 item 4): off until BinderBackup:Folder is set.
builder.Services.Configure<DecoSOP.Services.Backup.BinderBackupOptions>(builder.Configuration.GetSection("BinderBackup"));
builder.Services.AddSingleton<Func<DecoSOP.Services.Backup.BinderBackupRunner>>(sp => () => new DecoSOP.Services.Backup.BinderBackupRunner(
    onlineDbPath,
    sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DecoSOP.Services.Backup.BinderBackupOptions>>().Value,
    [folderSync.Sop.Root, folderSync.Doc.Root, SopFileService.GetUploadDirectory(), DocumentService.GetUploadDirectory()],
    TimeProvider.System));
builder.Services.AddSingleton<DecoSOP.Services.Backup.BinderBackupStatus>();
builder.Services.AddHostedService<DecoSOP.Services.Backup.BinderBackupBackgroundService>();

var app = builder.Build();

// Auto-create the database on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await SchemaUpgrader.EnsureTablesAsync(db);   // also adds tables new in this version (users, lists)

    var conn = db.Database.GetDbConnection();
    await conn.OpenAsync();
    try
    {
        // Enable WAL once — it persists in the DB file header, so every later connection opens in WAL
        // automatically (readers don't block the single writer). Per-connection busy_timeout is handled
        // by SqlitePragmaInterceptor. Setting WAL per-connection instead would be needlessly expensive.
        using var walCmd = conn.CreateCommand();
        walCmd.CommandText = "PRAGMA journal_mode=WAL;";
        await walCmd.ExecuteNonQueryAsync();
    }
    finally
    {
        await conn.CloseAsync();
    }

    // Ensure uploads directories exist
    DocumentService.GetUploadDirectory();
    SopFileService.GetUploadDirectory();

    // The ONLINE binder's database: new tables, the columns added since it first shipped, and
    // the Sop module's tables. The importer runs the same upgrade.
    await BinderDatabase.UpgradeAsync(onlineDbPath);
}

app.UseResponseCompression();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePages(async context =>
{
    // Don't re-execute for API routes — just return the raw status code
    if (context.HttpContext.Request.Path.StartsWithSegments("/api"))
        return;

    context.HttpContext.Response.Redirect("/not-found");
});
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Download / inline-preview / PDF-preview endpoints, mapped once per file module.
void MapFileApi<TFile>(string module, Library.Domain.LibraryArea area, Func<string> uploadDir) where TFile : class, IFileNode
{
    // A retired SOP's Word original is never served, even while the file is still on disk (spec §6.1).
    static IResult RetiredSop() => Results.Text("This SOP is retired.", "text/plain", statusCode: StatusCodes.Status410Gone);

    string? Resolve(TFile doc)
    {
        var path = Path.Combine(uploadDir(), doc.StoredFileName);
        return File.Exists(path) ? path : null;
    }

    app.MapGet($"/api/{module}/{{id:int}}/download", async (int id, AppDbContext db, DecoSOP.Components.Library.RetiredSopCheck retired) =>
    {
        if (await retired.IsRetiredFileAsync(area, id)) return RetiredSop();
        var doc = await db.Set<TFile>().FindAsync(id);
        var path = doc is null ? null : Resolve(doc);
        return path is null ? Results.NotFound() : Results.File(path, doc!.ContentType, doc.FileName);
    });

    // Inline preview (no Content-Disposition: attachment)
    app.MapGet($"/api/{module}/{{id:int}}/preview", async (int id, AppDbContext db, DecoSOP.Components.Library.RetiredSopCheck retired) =>
    {
        if (await retired.IsRetiredFileAsync(area, id)) return RetiredSop();
        var doc = await db.Set<TFile>().FindAsync(id);
        var path = doc is null ? null : Resolve(doc);
        return path is null ? Results.NotFound() : Results.File(path, doc!.ContentType, enableRangeProcessing: true);
    });

    // PDF preview — converts via LibreOffice on first access, then caches
    app.MapGet($"/api/{module}/{{id:int}}/preview-pdf", async (int id, AppDbContext db, DecoSOP.Components.Library.RetiredSopCheck retired) =>
    {
        if (await retired.IsRetiredFileAsync(area, id)) return RetiredSop();
        var doc = await db.Set<TFile>().FindAsync(id);
        var path = doc is null ? null : Resolve(doc);
        if (path is null) return Results.NotFound();

        var pdfPath = await PdfConversionService.GetOrCreatePdfAsync(path, doc!.StoredFileName);
        return pdfPath is null
            ? Results.Problem($"PDF conversion failed: {PdfConversionService.LastError ?? "Unknown error"}")
            : Results.File(pdfPath, "application/pdf", enableRangeProcessing: true);
    });
}

MapFileApi<OfficeDocument>("documents", Library.Domain.LibraryArea.Docs, DocumentService.GetUploadDirectory);
MapFileApi<SopFile>("sops", Library.Domain.LibraryArea.Sops, SopFileService.GetUploadDirectory);

// The exact Word revision the Word change screen asks a decision on (spec §6.6), as a PDF. The
// ordinary address /sops/{id} still leads readers to the official page.
app.MapGet("/api/sops/{id:int}/word-revision/{hash}", async (int id, string hash, DecoSOP.Services.Library.WordRevisionPreview preview,
    DecoSOP.Components.Library.RetiredSopCheck retired, CancellationToken ct) =>
{
    if (await retired.IsRetiredFileAsync(Library.Domain.LibraryArea.Sops, id))
        return Results.Text("This SOP is retired.", "text/plain", statusCode: StatusCodes.Status410Gone);
    var (status, pdf) = await preview.GetPdfAsync(id, hash, ct);
    return status switch
    {
        DecoSOP.Services.Library.RevisionPreviewStatus.Ready => Results.File(pdf!, "application/pdf", enableRangeProcessing: true),
        DecoSOP.Services.Library.RevisionPreviewStatus.ChangedAgain =>
            Results.Text("The Word file changed again. Reload the page and compare it again.", "text/plain", statusCode: StatusCodes.Status409Conflict),
        DecoSOP.Services.Library.RevisionPreviewStatus.NotConverted =>
            Results.Text("The server could not show this Word file. Download it and open it in Word instead.", "text/plain", statusCode: StatusCodes.Status500InternalServerError),
        _ => Results.Text("The Word file cannot be read right now. Try again later.", "text/plain", statusCode: StatusCodes.Status404NotFound),
    };
});

// Database export endpoint
app.MapGet("/api/settings/export-db", () =>
{
    if (!File.Exists(dbPath)) return Results.NotFound();
    return Results.File(dbPath, "application/octet-stream", "decosop-backup.db");
});

// ONLINE binder export. Unlike decosop.db this is the only copy of the pages, so it is taken
// with SQLite's online backup API rather than by copying the file: recent saves may still sit
// in the WAL, and a plain file copy would silently leave them out.
app.MapGet("/api/settings/export-online-db", async () =>
{
    if (!File.Exists(onlineDbPath)) return Results.NotFound();
    var tmp = Path.Combine(Path.GetTempPath(), $"decosop-online-{Guid.NewGuid():N}.db");
    await using (var source = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={onlineDbPath}"))
    await using (var target = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={tmp};Pooling=False"))
    {
        await source.OpenAsync();
        await target.OpenAsync();
        source.BackupDatabase(target);
    }
    var bytes = await File.ReadAllBytesAsync(tmp);
    File.Delete(tmp);
    return Results.File(bytes, "application/octet-stream", $"decosop-online-backup-{DateTime.Now:yyyy-MM-dd}.db");
});

// Printable ONLINE page: a bare document with just the title and content, which the viewer
// opens in a new tab and prints.
// Migration downloads (spec Appendix A 4.14, 4.16): the same rows the screens show. Read-only.
app.MapGet("/api/sop-changes.xlsx", async (string? kind, string? section,
    Core.Application.Messaging.IQueryHandler<Sop.Application.Queries.GetChangesSinceSwitch.GetChangesSinceSwitchQuery, Sop.Application.Queries.GetChangesSinceSwitch.ChangesSinceSwitch> changes) =>
{
    var report = await changes.HandleAsync(new Sop.Application.Queries.GetChangesSinceSwitch.GetChangesSinceSwitchQuery(
        Enum.TryParse<Sop.Application.Queries.GetChangesSinceSwitch.ChangeKind>(kind, out var k) ? k : null, section));
    return Results.File(DecoSOP.Services.Library.SopExports.ChangesWorkbook(report),
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Changes since switching to Binder {DateTime.Now:yyyy-MM-dd}.xlsx");
});

app.MapGet("/api/sop-archive/{id:int}.csv", async (int id,
    Core.Application.Messaging.IQueryHandler<Sop.Application.Queries.GetArchiveBatch.GetArchiveBatchQuery, Sop.Application.Queries.GetArchiveBatch.ArchiveManifest?> batches) =>
    await batches.HandleAsync(new Sop.Application.Queries.GetArchiveBatch.GetArchiveBatchQuery(id)) is { } manifest
        ? Results.File(DecoSOP.Services.Library.SopExports.ManifestCsv(manifest), "text/csv", $"Archive batch {id}.csv")
        : Results.NotFound());

app.MapGet("/api/online/pages/{id:int}/print", async (int id, OnlineBinderService online) =>
{
    var page = await online.GetPageAsync(id);
    if (page is null) return Results.NotFound();
    var title = System.Net.WebUtility.HtmlEncode(page.Title);
    // The house style (margins, 14pt centered title, 10pt body) comes from the same stylesheet
    // the page view and editor use; @page in it sets the printed margins.
    var html = $$"""
        <!DOCTYPE html>
        <html lang="en"><head><meta charset="utf-8"><title>{{title}}</title>
        <link rel="stylesheet" href="/css/online-doc.css">
        <style> body { margin: 0; } </style></head>
        <body class="online-doc"><h1 class="online-doc-title">{{title}}</h1>{{OnlineHtml.Sanitize(page.Html)}}</body></html>
        """;
    return Results.Content(html, "text/html; charset=utf-8");
});

app.Run();

// Reached on graceful shutdown. Explicit because the extract-report branch above returns an
// exit code, which makes the entry point int-returning.
return 0;
