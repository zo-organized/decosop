using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using AngleSharp.Html.Parser;
using DecoSOP.Data;
using DecoSOP.Models;
using DecoSOP.Services.Library;
using Microsoft.EntityFrameworkCore;
using Sop.Application.Commands.ImportWordSop;
using Sop.Application.Commands.RecheckWordSource;

namespace DecoSOP.Services.Online;

/// <summary>
/// Which parts of the protocols library are brought into the ONLINE binder. These are the
/// office's own rules for what counts as a live protocol: work-in-progress and filing-queue
/// folders, and the archive/reference folders that start with "z", stay behind — apart from the
/// two "z" folders that are in active use.
/// </summary>
public static class WordImportRules
{
    private static readonly string[] ExcludedPhrases = ["TO FILE", "TO GO THRU"];
    private static readonly string[] KeptZFolders = ["z CATALOGS", "z QUICK REFS"];

    public static readonly IReadOnlySet<string> WordExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".docx", ".docm", ".doc" };

    /// <summary>Applied to every folder at every depth, so an archive inside a department is skipped too.</summary>
    public static bool SkipFolder(string name)
        => IsWorkInProgress(name)
           || name.Trim().Equals("tmp", StringComparison.OrdinalIgnoreCase)   // scripting scratch space, not protocols
           || (name.StartsWith('z') || name.StartsWith('Z'))
              && !KeptZFolders.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);

    public static bool SkipFile(string fileName)
        => fileName.StartsWith("~$")   // Word's lock file for a document someone has open
           || IsWorkInProgress(fileName)
           || !WordExtensions.Contains(Path.GetExtension(fileName));

    private static bool IsWorkInProgress(string name)
        => name.StartsWith('!')
           || ExcludedPhrases.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// One-off migration of Word protocols into the ONLINE binder, run from the command line:
///
///   DecoSOP.exe import-online "&lt;folder&gt;" --sop-root &lt;path&gt; [--db &lt;path&gt;]
///       [--catalog-db &lt;path&gt;] [--dry-run]
///   DecoSOP.exe import-online "&lt;folder&gt;" --module doc [--db &lt;path&gt;] [--dry-run]
///
/// The folder structure is recreated as binder folders, each Word file becomes a page titled with
/// its file name, and the content is converted to the binder's house style. Re-running is safe,
/// so an interrupted import can simply be started again: an SOP import skips a Word file that
/// already has an SOP record (matched by its path under the SOP root, never by title, spec §6.7);
/// a Docs import skips a page whose title already exists in its folder.
///
/// The database is first upgraded exactly as the app upgrades it at start-up
/// (<see cref="BinderDatabase.UpgradeAsync"/>), so an existing Binder gets the new tables and columns.
///
/// SOP imports (the default) also create an Imported SOP record for each page, in the same
/// transaction as the page (spec §6.1): the Word file's path under the SOP root (--sop-root,
/// required: there is no default, because a wrong root can still match some catalog entries by
/// accident), its catalog ID looked up by that path in the file catalog
/// (--catalog-db, default decosop.db beside the Binder database), and the SHA-256 of the exact
/// bytes that were converted.
///
/// The import folder may be one department inside the SOP root (spec §8.4): it must then lie
/// inside --sop-root, and both the stored paths and the Binder folders are built from the SOP
/// root, so the department is kept as a folder and a later import from the root matches the same
/// files. An SOP import is refused before anything is written (the Binder database is not even
/// created or upgraded) when --sop-root is missing, when the folder has no Word files to import,
/// or when none of its files is in the catalog (almost always a wrong --sop-root). A single file not found in the catalog is still imported,
/// and is shown as an exception in Review imports until it can be matched.
/// </summary>
public static class WordImporter
{
    private sealed record Candidate(string FullPath, IReadOnlyList<string> Folders, string Title);

    /// <summary>
    /// When go-live happened, read without creating or upgrading anything: null for a database that
    /// does not exist yet or has no go-live marker.
    /// </summary>
    internal static async Task<DateTime?> MigrationClosedAsync(string dbPath)
    {
        if (!File.Exists(dbPath)) return null;
        await using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'SopMigrationClosure'";
        if (System.Convert.ToInt64(await cmd.ExecuteScalarAsync()) == 0) return null;
        cmd.CommandText = "SELECT ClosedAt FROM SopMigrationClosure LIMIT 1";
        var value = await cmd.ExecuteScalarAsync();
        return value is string text ? DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal) : null;
    }

    public static async Task<int> RunAsync(string[] args)
    {
        var folder = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        if (folder is null || !Directory.Exists(folder))
        {
            PrintUsage();
            return 1;
        }

        var module = Option(args, "--module") ?? OnlineModule.Sop;
        if (!OnlineModule.IsValid(module))
        {
            Console.Error.WriteLine("--module must be 'sop' or 'doc'.");
            return 1;
        }
        var dbPath = Option(args, "--db") ?? Path.Combine(AppContext.BaseDirectory, "decosop-online.db");
        var dryRun = args.Contains("--dry-run", StringComparer.OrdinalIgnoreCase);
        var isSop = module == OnlineModule.Sop;
        var folderFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var sopRootOption = Option(args, "--sop-root");
        if (isSop && sopRootOption is null)
        {
            Console.Error.WriteLine("An SOP import needs --sop-root: the SOP folder the app syncs (FolderSync:Sop:Root), "
                + "even when importing one department inside it. Nothing was imported.");
            PrintUsage();
            return 1;
        }
        var sopRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sopRootOption ?? folder));

        // After go-live the importer is closed for SOPs (spec §6.7): refused before anything is
        // written, the dry run included. New SOPs come from the Binder (New page, Import Word document).
        if (isSop && await MigrationClosedAsync(dbPath) is { } closedAt)
        {
            Console.Error.WriteLine($"Go-live happened on {closedAt.ToLocalTime():yyyy-MM-dd}: Word SOPs are no longer imported. "
                + "Create the SOP in the Binder instead (New page, or Import Word document). Nothing was imported.");
            return 1;
        }

        // SOP paths and Binder folders are both built from the SOP root, so the import folder
        // has to be inside it (a department folder, or the root itself).
        IReadOnlyList<string> rootChain = [];
        if (isSop)
        {
            var fromRoot = Path.GetRelativePath(sopRoot, folderFull);
            if (fromRoot == ".") fromRoot = "";
            if (Path.IsPathRooted(fromRoot) || fromRoot == ".." || fromRoot.StartsWith(".." + Path.DirectorySeparatorChar))
            {
                Console.Error.WriteLine($"The import folder {folderFull} is not inside the SOP root {sopRoot}. Nothing was imported.");
                return 1;
            }
            rootChain = fromRoot.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        }

        var candidates = Collect(folder, rootChain);
        Console.WriteLine($"Found {candidates.Count} Word file(s) to import from {folder}");

        var catalogPath = Option(args, "--catalog-db")
                          ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath))!, "decosop.db");
        var catalog = isSop ? await LoadCatalogAsync(catalogPath) : new Dictionary<string, int>();
        string RelPath(Candidate c) => Path.GetRelativePath(sopRoot, Path.GetFullPath(c.FullPath)).Replace('\\', '/');
        if (isSop && candidates.Count == 0)
        {
            Console.Error.WriteLine($"There are no Word files to import in {folderFull}, so nothing was imported.");
            return 1;
        }
        if (isSop)
        {
            var matched = candidates.Count(c => catalog.ContainsKey(RelPath(c)));
            Console.WriteLine($"File catalog: {matched} of {candidates.Count} file(s) found in {catalogPath}; paths are relative to {sopRoot}");
            if (matched == 0)
            {
                Console.Error.WriteLine("None of these Word files is in the file catalog, so nothing was imported. "
                    + "Check that --sop-root is the SOP folder the app syncs, and that --catalog-db is the app's decosop.db.");
                return 1;
            }
        }

        if (dryRun)
        {
            foreach (var group in candidates.GroupBy(c => c.Folders.FirstOrDefault() ?? "(top level)").OrderBy(g => g.Key))
                Console.WriteLine($"  {group.Count(),5}  {group.Key}");
            return 0;
        }

        // Same upgrade as the app's start-up: new tables, added columns, Sop tables.
        await BinderDatabase.UpgradeAsync(dbPath);
        var options = new DbContextOptionsBuilder<OnlineDbContext>().UseSqlite(BinderDatabase.ConnectionString(dbPath)).Options;
        await using var db = new OnlineDbContext(options);
        Console.WriteLine($"Importing into {dbPath} (module: {module})");

        var sopUow = Sop.Infrastructure.DependencyInjection.CreateUnitOfWork(BinderDatabase.ConnectionString(dbPath), new BinderSopPageStoreFactory());
        var importSop = new ImportWordSopCommandHandler(sopUow, TimeProvider.System);
        var recheckSop = new RecheckWordSourceCommandHandler(sopUow, TimeProvider.System);
        var sopReader = Sop.Infrastructure.DependencyInjection.CreateReader(BinderDatabase.ConnectionString(dbPath));

        var sections = new SectionResolver(db, module);
        await sections.LoadAsync();

        var reportPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath))!,
            $"online-import-report-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        var report = new StringBuilder("Status,File,Detail\r\n");
        int imported = 0, refreshed = 0, skipped = 0, failed = 0;
        var clock = Stopwatch.StartNew();

        using var docConverter = new LegacyDocConverter();

        // Converts exactly these bytes (the ones hashed) to the Binder's sanitised house style.
        (string Html, IReadOnlyList<string> Warnings) Convert(byte[] bytes, Candidate c)
        {
            var snapshot = docConverter.Snapshot(bytes, Path.GetExtension(c.FullPath));
            var docxPath = Path.GetExtension(c.FullPath).Equals(".doc", StringComparison.OrdinalIgnoreCase)
                ? docConverter.ToDocx(snapshot)
                : snapshot;

            var (docx, colorStyleMap) = WordColors.Tag(docxPath);
            Mammoth.IResult<string> converted;
            using (docx)
            {
                var converter = new Mammoth.DocumentConverter();
                if (colorStyleMap.Length > 0) converter = converter.AddStyleMap(colorStyleMap);
                converted = converter.ConvertToHtml(docx);
            }
            foreach (var temp in new[] { snapshot, docxPath }.Distinct())
                try { File.Delete(temp); } catch (IOException) { }   // the rest go with the temp folder
            var html = OnlineHtml.Sanitize(ApplyHouseStyle(converted.Value, c.Title));
            if (html.Length > OnlineHtml.MaxHtmlChars)
                throw new InvalidOperationException("Converted page is larger than the binder allows");
            return (html, converted.Warnings.Select(w => w.ToString() ?? "").ToList());
        }

        for (var i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            try
            {
                // Read the file once: the hash recorded is of exactly the bytes that are converted,
                // even if someone saves the Word file while the import runs.
                var bytes = await File.ReadAllBytesAsync(c.FullPath);
                var sourceHash = SourceHash.Of(bytes);
                var relPath = RelPath(c);

                // SOPs are matched by their Word file, never by title: two files with the same title
                // are two SOPs, and a file that already has an SOP never creates a second one (§6.7).
                // Unchanged: skipped (working copy and review kept). Changed before publish: converted
                // again into a new version of the same page, needing another review. Changed after
                // publish: never re-converted; the Binder page stays official.
                if (isSop && await sopReader.GetBySourcePathAsync(relPath) is { } existing)
                {
                    var changed = !global::Sop.Domain.SopRecord.SameHash(existing.CurrentConvertedHash, sourceHash);
                    var newHtml = changed && existing.IsWorkingCopy ? Convert(bytes, c).Html : null;
                    var recheck = await recheckSop.HandleAsync(new RecheckWordSourceCommand(existing.SopId, sourceHash, newHtml));
                    if (recheck == WordSourceRecheck.ChangedConvertedAgain) refreshed++; else skipped++;
                    report.Append(Csv(recheck == WordSourceRecheck.ChangedConvertedAgain ? "refreshed" : "skipped", c.FullPath, recheck switch
                    {
                        WordSourceRecheck.Unchanged => "already imported, unchanged",
                        WordSourceRecheck.ChangedConvertedAgain => "changed since conversion: converted again as a new page version; any review cleared; needs another review",
                        WordSourceRecheck.ChangedFlaggedForReview => "changed since conversion: flagged in Review imports",
                        WordSourceRecheck.ChangedOfficialKept => "changed since publish: not converted again; the Binder page stays official",
                        WordSourceRecheck.NotAnSop => "marked Not an SOP: stays an ordinary Word file",
                        _ => "SOP retired",
                    }));
                    continue;
                }

                var sectionId = await sections.EnsureAsync(c.Folders);
                if (!isSop && await db.Pages.AnyAsync(p => p.Module == module && p.SectionId == sectionId
                                                           && p.Title == c.Title && p.DeletedAt == null))
                {
                    skipped++;
                    report.Append(Csv("skipped", c.FullPath, "already imported"));
                    continue;
                }
                var (html, warnings) = Convert(bytes, c);
                var modified = File.GetLastWriteTimeUtc(c.FullPath);
                var notes = warnings.Count == 0 ? "" : $"{warnings.Count} formatting note(s): {string.Join("; ", warnings.Take(3))}";
                if (isSop)
                {
                    // Page and SOP record in one transaction: a failure leaves neither behind,
                    // so a re-run imports the file cleanly.
                    int? catalogId = catalog.TryGetValue(relPath, out var id) ? id : null;
                    var result = await importSop.HandleAsync(new ImportWordSopCommand(sectionId, c.Title, html, modified,
                        relPath, catalogId, sourceHash, bytes.LongLength, modified));
                    if (!result.Succeeded) throw new InvalidOperationException(result.Message);
                    if (catalogId is null) notes = ("not in the file catalog; " + notes).TrimEnd(' ', ';');
                }
                else
                {
                    var sort = await db.Pages.Where(p => p.Module == module && p.SectionId == sectionId)
                        .MaxAsync(p => (int?)p.SortOrder) ?? -1;
                    db.Pages.Add(new OnlinePage
                    {
                        Module = module, SectionId = sectionId, Title = c.Title, Html = html,
                        SortOrder = sort + 1, Version = 1, CreatedAt = modified, UpdatedAt = modified, SavedBy = "Word import"
                    });
                    await db.SaveChangesAsync();
                }

                imported++;
                report.Append(Csv("imported", c.FullPath, notes));
            }
            catch (Exception ex)
            {
                failed++;
                db.ChangeTracker.Clear();
                report.Append(Csv("failed", c.FullPath, $"{ex.GetType().Name}: {ex.Message}"));
            }

            if ((i + 1) % 25 == 0 || i == candidates.Count - 1)
                Console.WriteLine($"  {i + 1}/{candidates.Count}  imported {imported}, converted again {refreshed}, skipped {skipped}, failed {failed}  ({clock.Elapsed:mm\\:ss})");
        }

        await File.WriteAllTextAsync(reportPath, report.ToString(), Encoding.UTF8);
        Console.WriteLine($"Done: imported {imported}, converted again {refreshed}, skipped {skipped}, failed {failed}. Report: {reportPath}");
        return failed > 0 ? 2 : 0;
    }

    /// <summary>The SOP file catalog as relative path → catalog ID (empty if there is no catalog).</summary>
    private static async Task<Dictionary<string, int>> LoadCatalogAsync(string catalogPath)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        if (!File.Exists(catalogPath)) return map;
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={catalogPath};Mode=ReadOnly").Options;
        await using var catalog = new AppDbContext(options);
        foreach (var f in await catalog.SopFiles.AsNoTracking().Select(f => new { f.Id, f.StoredFileName }).ToListAsync())
            map[f.StoredFileName] = f.Id;
        return map;
    }

    /// <summary>
    /// Walk the folder, pruning excluded folders rather than visiting and discarding them. Each
    /// file's Binder folders start with <paramref name="rootChain"/>: the import folder's own
    /// place under the SOP root.
    /// </summary>
    private static List<Candidate> Collect(string root, IReadOnlyList<string> rootChain)
    {
        var list = new List<Candidate>();
        void Walk(string dir, List<string> chain)
        {
            IEnumerable<string> files = [], subdirs = [];
            try
            {
                files = Directory.EnumerateFiles(dir);
                subdirs = Directory.EnumerateDirectories(dir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return; }

            foreach (var f in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(f);
                if (WordImportRules.SkipFile(name)) continue;
                var title = Path.GetFileNameWithoutExtension(name).Trim();
                if (title.Length > 200) title = title[..200];
                list.Add(new Candidate(f, chain.ToList(), title));
            }

            foreach (var d in subdirs.OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(d);
                if (WordImportRules.SkipFolder(name)) continue;
                chain.Add(name.Trim());
                Walk(d, chain);
                chain.RemoveAt(chain.Count - 1);
            }
        }
        Walk(root, rootChain.Select(n => n.Trim()).ToList());
        return list;
    }

    /// <summary>
    /// Bring converted Word content into the binder's house style:
    /// the page title is shown above the content, so a first paragraph or heading that just
    /// repeats it is dropped; and wide tables are tagged to step their text down until they fit
    /// between the margins.
    /// </summary>
    internal static string ApplyHouseStyle(string html, string title)
    {
        var doc = new HtmlParser().ParseDocument($"<body>{html}</body>");
        var body = doc.Body!;

        // Leading empty paragraphs, then a repeated title.
        while (body.FirstElementChild is { } first && first.LocalName == "p"
               && string.IsNullOrWhiteSpace(first.TextContent) && first.QuerySelector("img") is null)
            first.Remove();
        if (body.FirstElementChild is { } lead && Normalize(lead.TextContent) == Normalize(title)
            && lead.QuerySelector("img, table") is null)
            lead.Remove();

        // Text colour (e.g. red for "new content awaiting approval"), tagged by WordColors.
        foreach (var span in body.QuerySelectorAll("span[class^='deco-color-']"))
        {
            var hex = span.ClassName!["deco-color-".Length..];
            span.RemoveAttribute("class");
            if (WordColors.IsHex(hex)) span.SetAttribute("style", $"color:#{hex}");
        }

        foreach (var table in body.QuerySelectorAll("table"))
        {
            var columns = table.QuerySelectorAll("tr")
                .Select(tr => tr.Children.Where(c => c.LocalName is "td" or "th")
                    .Sum(c => int.TryParse(c.GetAttribute("colspan"), out var span) && span > 0 ? span : 1))
                .DefaultIfEmpty(0).Max();
            var fit = columns switch { >= 12 => "fit-7", >= 9 => "fit-8", >= 6 => "fit-9", _ => null };
            if (fit is not null) table.ClassList.Add(fit);
        }

        return body.InnerHtml;
    }

    private static string Normalize(string s)
        => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim().ToUpperInvariant();

    private static void PrintUsage()
    {
        Console.Error.WriteLine("Usage: DecoSOP.exe import-online \"<folder>\" --sop-root <path> [--db <path>] [--catalog-db <path>] [--dry-run]");
        Console.Error.WriteLine("       DecoSOP.exe import-online \"<folder>\" --module doc [--db <path>] [--dry-run]");
    }

    private static string? Option(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string Csv(string status, string path, string detail)
        => $"{status},\"{path.Replace("\"", "\"\"")}\",\"{detail.Replace("\"", "\"\"")}\"\r\n";

    /// <summary>Finds or creates the binder folder for a chain of folder names.</summary>
    private sealed class SectionResolver(OnlineDbContext db, string module)
    {
        private readonly Dictionary<(int Parent, string Name), int> _ids = new();

        public async Task LoadAsync()
        {
            foreach (var s in await db.Sections.AsNoTracking().Where(s => s.Module == module).ToListAsync())
                _ids[(s.ParentId ?? 0, s.Name.ToUpperInvariant())] = s.Id;
        }

        public async Task<int?> EnsureAsync(IReadOnlyList<string> chain)
        {
            int? parent = null;
            foreach (var name in chain)
            {
                var key = (parent ?? 0, name.ToUpperInvariant());
                if (!_ids.TryGetValue(key, out var id))
                {
                    var section = new OnlineSection { Module = module, Name = name, ParentId = parent };
                    db.Sections.Add(section);
                    await db.SaveChangesAsync();
                    id = section.Id;
                    _ids[key] = id;
                }
                parent = id;
            }
            return parent;
        }
    }
}

/// <summary>
/// Mammoth keeps structure (bold, lists, tables) but drops text colour, and the protocols use
/// colour for meaning — red marks new content awaiting approval. Mammoth does map character
/// styles, so each coloured run in an in-memory copy of the document is given a made-up
/// character style named after its colour, with a style-map rule turning it into a span;
/// <see cref="WordImporter.ApplyHouseStyle"/> then turns that span into an inline colour.
/// Runs that already have a character style keep it (it may carry meaning Mammoth maps itself).
/// </summary>
internal static class WordColors
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string StylePrefix = "DecoColor";

    public static bool IsHex(string s) => s.Length == 6 && s.All(char.IsAsciiHexDigit);

    /// <summary>The document as a stream ready for Mammoth, and the style map for its colours ("" if none).</summary>
    public static (Stream Docx, string StyleMap) Tag(string docxPath)
    {
        var stream = new MemoryStream();
        using (var file = File.OpenRead(docxPath)) file.CopyTo(stream);

        var colors = new SortedSet<string>();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var documentEntry = zip.GetEntry("word/document.xml");
            var stylesEntry = zip.GetEntry("word/styles.xml");
            if (documentEntry is not null && stylesEntry is not null)
            {
                var document = Load(documentEntry);
                foreach (var rPr in document.Descendants(W + "r").Select(r => r.Element(W + "rPr")).OfType<XElement>())
                {
                    var hex = rPr.Element(W + "color")?.Attribute(W + "val")?.Value.ToUpperInvariant();
                    if (hex is null || !IsHex(hex) || IsNearBlack(hex) || rPr.Element(W + "rStyle") is not null) continue;
                    rPr.AddFirst(new XElement(W + "rStyle", new XAttribute(W + "val", StylePrefix + hex)));
                    colors.Add(hex);
                }

                if (colors.Count > 0)
                {
                    var styles = Load(stylesEntry);
                    foreach (var hex in colors)
                        styles.Root!.Add(new XElement(W + "style",
                            new XAttribute(W + "type", "character"), new XAttribute(W + "customStyle", "1"),
                            new XAttribute(W + "styleId", StylePrefix + hex),
                            new XElement(W + "name", new XAttribute(W + "val", $"{StylePrefix} {hex}"))));
                    Save(documentEntry, document);
                    Save(stylesEntry, styles);
                }
            }
        }

        stream.Position = 0;
        var map = string.Join("\n", colors.Select(hex => $"r[style-name='{StylePrefix} {hex}'] => span.deco-color-{hex}"));
        return (stream, map);
    }

    // Black and near-black is just "text"; tagging it would only add noise to every page.
    private static bool IsNearBlack(string hex)
        => Enumerable.Range(0, 3).Max(i => Convert.ToInt32(hex.Substring(i * 2, 2), 16)) < 0x50;

    private static XDocument Load(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        return XDocument.Load(s);
    }

    private static void Save(ZipArchiveEntry entry, XDocument xml)
    {
        using var s = entry.Open();
        s.SetLength(0);
        xml.Save(s, SaveOptions.DisableFormatting);
    }
}

/// <summary>
/// Turns legacy .doc files into .docx so they can be converted like the rest. Uses LibreOffice
/// when it is installed (as on a server), otherwise Microsoft Word through automation (as on an
/// office PC). Converted copies go to a temporary folder that is removed afterwards; the
/// originals are only ever opened read-only.
/// </summary>
internal sealed class LegacyDocConverter : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"decosop-import-{Guid.NewGuid():N}");
    private dynamic? _word;
    private int _counter;

    /// <summary>Writes the bytes read from an original to a private temporary file, for conversion.</summary>
    public string Snapshot(byte[] bytes, string extension)
    {
        Directory.CreateDirectory(_tempDir);
        var path = Path.Combine(_tempDir, $"src-{++_counter}{extension}");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public string ToDocx(string docPath)
    {
        Directory.CreateDirectory(_tempDir);
        var target = Path.Combine(_tempDir, $"{++_counter}.docx");

        var soffice = PdfConversionService.GetSofficePath();
        if (soffice is not null)
        {
            // Copy under a unique name first: LibreOffice names its output after the input.
            var src = Path.Combine(_tempDir, $"{_counter}.doc");
            File.Copy(docPath, src, overwrite: true);
            var profile = Path.Combine(_tempDir, "lo-profile");
            using var p = Process.Start(new ProcessStartInfo(soffice,
                $"--headless --norestore -env:UserInstallation=file:///{profile.Replace('\\', '/')} --convert-to docx --outdir \"{_tempDir}\" \"{src}\"")
            { UseShellExecute = false, CreateNoWindow = true })!;
            if (!p.WaitForExit(TimeSpan.FromMinutes(2))) { try { p.Kill(true); } catch { } }
        }
        else
        {
            _word ??= StartWord();
            var missing = Type.Missing;
            // FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument: a dummy
            // password makes a protected file fail instead of stopping the import on a prompt.
            dynamic doc = WhenWordIsFree(() => _word.Documents.Open(docPath, false, true, false, "decosop-no-password",
                missing, missing, missing, missing, missing, missing, false));
            try { WhenWordIsFree(() => doc.SaveAs2(target, 16)); }   // 16 = wdFormatDocumentDefault (.docx)
            finally { WhenWordIsFree(() => doc.Close(0)); }
        }

        if (!File.Exists(target)) throw new InvalidOperationException("Could not convert this .doc file");
        return target;
    }

    /// <summary>
    /// Word turns automation calls away with RPC_E_SERVERCALL_RETRYLATER while it is still busy
    /// with the previous document (it surfaces as a COMException, or as a MissingMemberException
    /// when the rejection hits the late-bound lookup). That is a "try again", not a failure.
    /// </summary>
    private static object? WhenWordIsFree(Func<object?> call)
    {
        const int RetryLater = unchecked((int)0x8001010A);
        for (var attempt = 1; ; attempt++)
        {
            try { return call(); }
            catch (Exception ex) when (attempt < 20
                && (ex.HResult == RetryLater || ex.Message.Contains("0x8001010A", StringComparison.OrdinalIgnoreCase)))
            {
                Thread.Sleep(250 * Math.Min(attempt, 8));
            }
        }
    }

    private static void WhenWordIsFree(Action call) => WhenWordIsFree(() => { call(); return null; });

    private static dynamic StartWord()
    {
        var type = Type.GetTypeFromProgID("Word.Application")
                   ?? throw new InvalidOperationException("Neither LibreOffice nor Microsoft Word is installed, so .doc files cannot be read");
        dynamic word = Activator.CreateInstance(type)!;
        word.Visible = false;
        word.DisplayAlerts = 0;
        return word;
    }

    public void Dispose()
    {
        try { _word?.Quit(0); } catch { }
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }
}
