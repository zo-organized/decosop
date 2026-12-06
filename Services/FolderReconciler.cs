using DecoSOP.Data;
using DecoSOP.Models;
using Microsoft.EntityFrameworkCore;

namespace DecoSOP.Services;

/// <summary>
/// Reconciles a module's DB rows (categories + files) with the files actually on disk
/// under a root folder. Non-destructive: matches by relative path and preserves row IDs
/// (and therefore the per-user preferences keyed to them). Idempotent — re-running with
/// no disk changes performs no writes. Reads file metadata only (never content), so it
/// does not force OneDrive "Files On-Demand" hydration.
///
/// Ordering matters because of the unique (CategoryId, Title) index. A pass works out the
/// whole target state in memory first, then writes in an order that can never collide:
///   1. create any missing categories
///   2. delete rows whose files are really gone (and their preferences)
///   3. park every row that changes category or title on a unique placeholder title
///   4. write final categories/titles, metadata updates and new rows
///   5. prune empty categories
/// All of it runs in one transaction, so a failed pass changes nothing.
///
/// Rows are only ever deleted when their file is absent from a folder that was read
/// successfully. A folder that cannot be read (or a file whose metadata cannot be read)
/// keeps its rows untouched until a later pass can see it.
/// </summary>
/// <summary>
/// The File capability's removal hook: "should references to these removed files be kept?"
/// Another module (Sop) answers it; the folder sync knows nothing about why. Throwing means
/// "can't answer now" — the sync then keeps everything and asks again on a later pass.
/// </summary>
public interface IRemovedFileReferencePolicy
{
    /// <summary>The subset of <paramref name="removedFileIds"/> whose preferences must be kept.</summary>
    Task<IReadOnlySet<int>> KeepReferencesAsync(string fileEntityType, IReadOnlyCollection<int> removedFileIds, CancellationToken ct);
}

public static class FolderReconciler
{
    public readonly record struct Result(int Added, int Updated, int Removed)
    {
        public bool Changed => Added > 0 || Updated > 0 || Removed > 0;
    }

    public static async Task<Result> ReconcileAsync<TCat, TFile>(
        AppDbContext db, string root, string catEntityType, string fileEntityType,
        CancellationToken ct = default, ILogger? logger = null, IRemovedFileReferencePolicy? keepReferences = null)
        where TCat : class, ICategoryNode, new()
        where TFile : class, IFileNode, new()
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return default;
        var scan = ScanDisk(root, ct);
        return await ReconcileAsync<TCat, TFile>(db, scan, root, catEntityType, fileEntityType, ct, logger, keepReferences);
    }

    /// <summary>Reads the folder tree (metadata only) into a <see cref="DiskScan"/>.</summary>
    internal static DiskScan ScanDisk(string root, CancellationToken ct = default, Func<string, FileInfo>? readInfo = null)
    {
        readInfo ??= path => new FileInfo(path);
        var tree = FileScanUtil.ScanTree(root);
        var scan = new DiskScan();
        scan.FailedDirs.AddRange(tree.FailedDirectories);
        foreach (var d in tree.Directories) scan.DirChains.Add(d);

        foreach (var (relPath, fullPath) in tree.Files)
        {
            ct.ThrowIfCancellationRequested();
            long size; DateTime mtime;
            try
            {
                var fi = readInfo(fullPath);
                if (!fi.Exists)
                {
                    // The folder listing saw it, but Windows can't confirm it now (gone a moment
                    // ago, or existence couldn't be determined). Keep its row this pass; a later
                    // successful listing that no longer shows it is what proves it's gone.
                    scan.UnknownFiles.Add(relPath);
                    continue;
                }
                size = fi.Length;
                mtime = fi.LastWriteTimeUtc;
            }
            catch
            {
                // Listed but unreadable (locked / placeholder). It IS there, so its row must not
                // be deleted; a later pass will pick up its metadata.
                scan.UnknownFiles.Add(relPath);
                continue;
            }

            scan.Files.Add(new DiskFile(
                StoredName: relPath,
                Title: Trim200(FileScanUtil.CleanTitle(Path.GetFileName(fullPath))),
                FileName: Path.GetFileName(fullPath),
                ContentType: FileScanUtil.GetContentType(fullPath),
                Size: size,
                Mtime: mtime,
                Chain: FileScanUtil.CategoryChainForRelPath(relPath)));
        }
        return scan;
    }

    internal static async Task<Result> ReconcileAsync<TCat, TFile>(
        AppDbContext db, DiskScan scan, string root, string catEntityType, string fileEntityType,
        CancellationToken ct = default, ILogger? logger = null, IRemovedFileReferencePolicy? keepReferences = null)
        where TCat : class, ICategoryNode, new()
        where TFile : class, IFileNode, new()
    {
        foreach (var dir in scan.FailedDirs)
            logger?.LogWarning("Folder sync: could not read folder '{Folder}' under {Root}; its entries are kept as they are this pass",
                dir.Length == 0 ? "(root)" : dir, root);

        // Root unreadable: we know nothing, so change nothing.
        if (scan.FailedDirs.Contains(""))
            return default;

        var phase = "load";
        try
        {
            return await RunAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException($"Folder sync for {root} stopped during the '{phase}' step; nothing was changed.", ex);
        }

        async Task<Result> RunAsync()
        {
            // --- Load DB state ---
            var cats = await db.Set<TCat>().ToListAsync(ct);
            var files = await db.Set<TFile>().ToListAsync(ct);

            var diskByStored = new Dictionary<string, DiskFile>(StringComparer.Ordinal);
            foreach (var d in scan.Files) diskByStored[d.StoredName] = d;
            var fileByStored = new Dictionary<string, TFile>(StringComparer.Ordinal);
            foreach (var f in files) fileByStored[f.StoredFileName] = f;

            var catByKey = new Dictionary<(int Parent, string Name), TCat>();
            foreach (var c in cats) catByKey[(c.ParentId ?? -1, c.Name)] = c;
            var catMaxSort = new Dictionary<int, int>();
            foreach (var c in cats)
                catMaxSort[c.ParentId ?? -1] = Math.Max(catMaxSort.GetValueOrDefault(c.ParentId ?? -1, -1), c.SortOrder);
            var fileMaxSort = new Dictionary<int, int>();
            foreach (var f in files)
                fileMaxSort[f.CategoryId] = Math.Max(fileMaxSort.GetValueOrDefault(f.CategoryId, -1), f.SortOrder);

            // --- Partition: present / protected (can't see it, keep it) / vanished / new ---
            var present = new List<(TFile Row, DiskFile Disk)>();
            var protectedRows = new List<TFile>();
            var vanished = new List<TFile>();
            foreach (var f in files)
            {
                if (diskByStored.TryGetValue(f.StoredFileName, out var d)) present.Add((f, d));
                else if (IsProtected(scan, f.StoredFileName)) protectedRows.Add(f);
                else vanished.Add(f);
            }
            var newOnDisk = scan.Files.Where(d => !fileByStored.ContainsKey(d.StoredName)).ToList();

            // --- Moves, matched in memory before any write (keeps Id + favorites) ---
            phase = "match moves";
            var moves = MatchMoves(vanished, newOnDisk);
            var movedRows = moves.Select(m => m.Row).ToHashSet();
            var movedTo = moves.Select(m => m.Disk.StoredName).ToHashSet(StringComparer.Ordinal);
            vanished = vanished.Where(f => !movedRows.Contains(f)).ToList();
            newOnDisk = newOnDisk.Where(d => !movedTo.Contains(d.StoredName)).ToList();

            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // --- 1. Categories for every target folder (no file rows are dirty yet) ---
            phase = "create categories";
            var catSet = db.Set<TCat>();
            var neededChains = new HashSet<string>(StringComparer.Ordinal);   // exact-case folder chains this pass needs
            async Task<int> EnsureChainAsync(IReadOnlyList<string> chain)
            {
                int? parentId = null;
                for (int i = 0; i < chain.Count; i++)
                {
                    var name = chain[i];
                    var key = (parentId ?? -1, name);
                    if (catByKey.TryGetValue(key, out var existing)) { parentId = existing.Id; continue; }

                    // Case-only folder rename ("Folder" -> "folder"): rename the category in place so
                    // it keeps its Id and favorites, instead of leaving an empty twin behind. Skipped
                    // when the old spelling is itself still wanted this pass (e.g. "General" for root files).
                    var prefix = string.Join("/", chain.Take(i));
                    var twin = catByKey.FirstOrDefault(kv => kv.Key.Parent == (parentId ?? -1)
                        && string.Equals(kv.Key.Name, name, StringComparison.OrdinalIgnoreCase)).Value;
                    if (twin is not null && !neededChains.Contains(prefix.Length == 0 ? twin.Name : prefix + "/" + twin.Name))
                    {
                        catByKey.Remove((parentId ?? -1, twin.Name));
                        twin.Name = name;
                        await db.SaveChangesAsync(ct);
                        catByKey[key] = twin;
                        parentId = twin.Id;
                        continue;
                    }

                    var sort = catMaxSort.GetValueOrDefault(parentId ?? -1, -1) + 1;
                    catMaxSort[parentId ?? -1] = sort;
                    var cat = new TCat { Name = name, SortOrder = sort, ParentId = parentId };
                    catSet.Add(cat);
                    await db.SaveChangesAsync(ct); // need the generated Id for the next level
                    catByKey[key] = cat;
                    parentId = cat.Id;
                }
                return parentId!.Value;
            }
            var catFor = new Dictionary<string, int>(StringComparer.Ordinal);
            var targetChains = present.Select(p => p.Disk).Concat(moves.Select(m => m.Disk)).Concat(newOnDisk)
                .Select(d => d.Chain).ToList();
            foreach (var chain in targetChains)
                for (int i = 1; i <= chain.Count; i++) neededChains.Add(string.Join("/", chain.Take(i)));
            foreach (var d in present.Select(p => p.Disk).Concat(moves.Select(m => m.Disk)).Concat(newOnDisk))
                catFor[d.StoredName] = await EnsureChainAsync(d.Chain);

            // --- Work out final titles. Rows that are not moving keep theirs; movers and new
            //     files only get "(n)" when a live row really holds the title. Rows being
            //     deleted this pass hold nothing. ---
            phase = "assign titles";
            var taken = new Dictionary<int, HashSet<string>>();
            HashSet<string> Taken(int catId) =>
                taken.TryGetValue(catId, out var s) ? s : taken[catId] = new(StringComparer.OrdinalIgnoreCase);

            foreach (var row in protectedRows) Taken(row.CategoryId).Add(row.Title);
            var movers = new List<(TFile Row, DiskFile Disk, string Desired)>();
            foreach (var (row, d) in present)
            {
                if (catFor[d.StoredName] == row.CategoryId) Taken(row.CategoryId).Add(row.Title);
                else movers.Add((row, d, row.Title));
            }
            movers.AddRange(moves.Select(m => (m.Row, m.Disk, m.Disk.Title)));
            movers.Sort((a, b) => string.CompareOrdinal(a.Disk.StoredName, b.Disk.StoredName));

            string Claim(int catId, string desired, string storedName)
            {
                var set = Taken(catId);
                var title = desired;
                for (int n = 2; set.Contains(title); n++) title = $"{desired} ({n})";
                if (title != desired)
                    logger?.LogInformation("Folder sync: title '{Title}' is already used in category {CategoryId}; '{StoredName}' is listed as '{Final}'",
                        desired, catId, storedName, title);
                set.Add(title);
                return title;
            }

            var finalOf = new List<(TFile Row, DiskFile Disk, int CatId, string Title)>();
            foreach (var (row, d, desired) in movers)
                finalOf.Add((row, d, catFor[d.StoredName], Claim(catFor[d.StoredName], desired, d.StoredName)));
            var inserts = newOnDisk.Select(d => (Disk: d, CatId: catFor[d.StoredName], Title: Claim(catFor[d.StoredName], d.Title, d.StoredName))).ToList();

            // --- 2. Delete rows whose files are really gone, and their preferences — except
            //     those the removal hook says to keep (e.g. an archived SOP original's Favorites) ---
            phase = "remove deleted files";
            var fileSet = db.Set<TFile>();
            var removedFileIds = vanished.Select(f => f.Id).ToList();
            if (vanished.Count > 0)
            {
                fileSet.RemoveRange(vanished);
                await db.SaveChangesAsync(ct);
            }
            var prefCandidates = removedFileIds.ToHashSet();
            if (keepReferences is not null)
            {
                // Preferences an earlier pass kept because the hook could not answer (or said
                // keep) are asked about again, so a temporary failure is never final.
                var liveIds = files.Select(f => f.Id).ToHashSet();
                var prefIds = await db.UserPreferences.Where(p => p.EntityType == fileEntityType)
                    .Select(p => p.EntityId).Distinct().ToListAsync(ct);
                prefCandidates.UnionWith(prefIds.Where(id => !liveIds.Contains(id)));
            }
            if (prefCandidates.Count > 0)
            {
                IReadOnlySet<int> keep = new HashSet<int>();
                if (keepReferences is not null)
                {
                    try { keep = await keepReferences.KeepReferencesAsync(fileEntityType, prefCandidates, ct); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // Fail safe: a failed lookup is never permission to erase a Favorite.
                        logger?.LogWarning(ex, "Folder sync: could not ask whether removed files' favorites should be kept; keeping all {Count} this pass", prefCandidates.Count);
                        keep = prefCandidates;
                    }
                }
                var drop = prefCandidates.Where(id => !keep.Contains(id)).ToList();
                if (drop.Count > 0)
                {
                    var prefs = await db.UserPreferences
                        .Where(p => p.EntityType == fileEntityType && drop.Contains(p.EntityId))
                        .ToListAsync(ct);
                    if (prefs.Count > 0)
                    {
                        db.UserPreferences.RemoveRange(prefs);
                        await db.SaveChangesAsync(ct);
                    }
                }
            }

            // --- 3. Park movers on unique placeholder titles so swaps and chains can't collide ---
            phase = "park moving files";
            var parked = finalOf.Where(m => m.Row.CategoryId != m.CatId || m.Row.Title != m.Title).ToList();
            if (parked.Count > 0)
            {
                foreach (var m in parked) m.Row.Title = $"\u0001sync-{m.Row.Id}";
                await db.SaveChangesAsync(ct);
            }

            // --- 4. Final positions, metadata, new rows ---
            phase = "apply changes";
            int updated = 0;
            foreach (var (row, d, catId, title) in finalOf)
            {
                row.CategoryId = catId;
                row.Title = title;
                row.StoredFileName = d.StoredName;
                row.FileName = d.FileName;
                row.ContentType = d.ContentType;
                row.FileSize = d.Size;
                row.UpdatedAt = d.Mtime;
                updated++;
            }
            var moverRows = finalOf.Select(m => m.Row).ToHashSet();
            foreach (var (row, d) in present)
            {
                if (moverRows.Contains(row)) continue;
                bool changed = false;
                if (row.FileSize != d.Size) { row.FileSize = d.Size; changed = true; }
                if (row.ContentType != d.ContentType) { row.ContentType = d.ContentType; changed = true; }
                if (changed) { row.UpdatedAt = d.Mtime; updated++; }
            }
            foreach (var (d, catId, title) in inserts)
            {
                var sort = fileMaxSort.GetValueOrDefault(catId, -1) + 1;
                fileMaxSort[catId] = sort;
                fileSet.Add(new TFile
                {
                    Title = title,
                    FileName = d.FileName,
                    StoredFileName = d.StoredName,
                    ContentType = d.ContentType,
                    FileSize = d.Size,
                    CategoryId = catId,
                    SortOrder = sort,
                    CreatedAt = d.Mtime,
                    UpdatedAt = d.Mtime
                });
            }
            await db.SaveChangesAsync(ct);

            // --- 5. Prune empty categories (never under a folder we couldn't read) ---
            phase = "prune empty folders";
            var removedCatIds = await PruneEmptyCategoriesAsync<TCat, TFile>(db, scan, ct);
            if (removedCatIds.Count > 0)
            {
                await db.SaveChangesAsync(ct);
                var catPrefs = await db.UserPreferences
                    .Where(p => p.EntityType == catEntityType && removedCatIds.Contains(p.EntityId))
                    .ToListAsync(ct);
                if (catPrefs.Count > 0)
                {
                    db.UserPreferences.RemoveRange(catPrefs);
                    await db.SaveChangesAsync(ct);
                }
            }

            phase = "commit";
            await tx.CommitAsync(ct);
            return new Result(inserts.Count, updated, vanished.Count);
        }
    }

    /// <summary>
    /// Pairs rows whose file vanished with new files that are the same file moved: same size
    /// and same file name (ignoring case). The name comes from the stored path, never the display
    /// title, which may carry a "(2)" from an earlier clash. Unambiguous one-to-one pairs are taken first; then the
    /// folder moves they reveal (old folder → new folder) settle ambiguous groups, which is what
    /// a whole-folder rename containing look-alike files needs. Anything still ambiguous is left
    /// as delete + add rather than guessed.
    /// </summary>
    private static List<(TFile Row, DiskFile Disk)> MatchMoves<TFile>(List<TFile> vanished, List<DiskFile> newOnDisk)
        where TFile : class, IFileNode
    {
        static string Key(long size, string storedName) => size + "\u001F" + NameOf(storedName);
        var goneByKey = vanished.GroupBy(f => Key(f.FileSize, f.StoredFileName), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var newByKey = newOnDisk.GroupBy(d => Key(d.Size, d.StoredName), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var moves = new List<(TFile Row, DiskFile Disk)>();
        var ambiguous = new List<(List<TFile> Gone, List<DiskFile> New)>();
        foreach (var (key, gone) in goneByKey)
        {
            if (!newByKey.TryGetValue(key, out var nw)) continue;
            if (gone.Count == 1 && nw.Count == 1) moves.Add((gone[0], nw[0]));
            else ambiguous.Add((gone, nw));
        }

        // Folder renames seen in the clear matches: old dir -> new dir (only if consistent).
        var dirMap = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (row, d) in moves)
        {
            var from = DirOf(row.StoredFileName);
            var to = DirOf(d.StoredName);
            if (!dirMap.TryGetValue(from, out var prev)) dirMap[from] = to;
            else if (prev is not null && !string.Equals(prev, to, StringComparison.OrdinalIgnoreCase))
                dirMap[from] = null;   // conflicting destinations: stays ambiguous for the whole pass
        }

        foreach (var (gone, nw) in ambiguous)
        {
            var used = new HashSet<DiskFile>();
            foreach (var row in gone.OrderBy(r => r.StoredFileName, StringComparer.Ordinal))
            {
                if (!dirMap.TryGetValue(DirOf(row.StoredFileName), out var to) || to is null) continue;
                var hits = nw.Where(d => !used.Contains(d)
                    && string.Equals(DirOf(d.StoredName), to, StringComparison.OrdinalIgnoreCase)).ToList();
                var rivals = gone.Count(r => r != row && string.Equals(DirOf(r.StoredFileName), DirOf(row.StoredFileName), StringComparison.OrdinalIgnoreCase));
                if (hits.Count == 1 && rivals == 0) { moves.Add((row, hits[0])); used.Add(hits[0]); }
            }
        }
        return moves;
    }

    private static string NameOf(string storedName)
    {
        var i = storedName.LastIndexOf('/');
        return i < 0 ? storedName : storedName[(i + 1)..];
    }

    private static string DirOf(string storedName)
    {
        var i = storedName.LastIndexOf('/');
        return i < 0 ? "" : storedName[..i];
    }

    /// <summary>True when the file sits in (or below) a folder that could not be read, or was listed but unreadable.</summary>
    private static bool IsProtected(DiskScan scan, string storedName)
    {
        if (scan.UnknownFiles.Contains(storedName)) return true;
        foreach (var dir in scan.FailedDirs)
            if (dir.Length == 0 || storedName.StartsWith(dir + "/", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static async Task<List<int>> PruneEmptyCategoriesAsync<TCat, TFile>(
        AppDbContext db, DiskScan scan, CancellationToken ct)
        where TCat : class, ICategoryNode, new()
        where TFile : class, IFileNode, new()
    {
        var cats = await db.Set<TCat>().ToListAsync(ct);
        var catById = cats.ToDictionary(c => c.Id);

        string ChainOf(TCat c)
        {
            var parts = new List<string>();
            var cur = c;
            while (cur is not null)
            {
                parts.Insert(0, cur.Name);
                cur = cur.ParentId is int pid && catById.TryGetValue(pid, out var p) ? p : null;
            }
            return string.Join("/", parts);
        }

        bool UnderUnreadable(string chain) => scan.FailedDirs.Any(dir =>
            string.Equals(chain, dir, StringComparison.OrdinalIgnoreCase)
            || chain.StartsWith(dir + "/", StringComparison.OrdinalIgnoreCase)
            || dir.StartsWith(chain + "/", StringComparison.OrdinalIgnoreCase));

        var fileCatIds = await db.Set<TFile>().Select(f => f.CategoryId).Distinct().ToListAsync(ct);
        var hasFiles = new HashSet<int>(fileCatIds);

        var removedIds = new List<int>();
        var alive = cats.ToList();
        bool any;
        do
        {
            any = false;
            var childParents = alive.Where(c => c.ParentId.HasValue).Select(c => c.ParentId!.Value).ToHashSet();
            foreach (var c in alive.ToList())
            {
                if (hasFiles.Contains(c.Id)) continue;           // has files
                if (childParents.Contains(c.Id)) continue;       // has children
                var chain = ChainOf(c);
                if (scan.DirChains.Contains(chain)) continue;    // still a real folder on disk
                if (UnderUnreadable(chain)) continue;            // can't see it this pass
                db.Set<TCat>().Remove(c);
                alive.Remove(c);
                removedIds.Add(c.Id);
                any = true;
            }
        } while (any);

        return removedIds;
    }

    private static string Trim200(string s) => s.Length > 200 ? s[..200] : s;

    /// <summary>What one pass saw on disk.</summary>
    internal sealed class DiskScan
    {
        public List<DiskFile> Files { get; } = [];
        /// <summary>Files listed but whose metadata could not be read (relative paths).</summary>
        public HashSet<string> UnknownFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Folders that could not be listed (relative paths, "" = root).</summary>
        public List<string> FailedDirs { get; } = [];
        /// <summary>Every folder seen, as "a/b/c".</summary>
        public HashSet<string> DirChains { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    internal readonly record struct DiskFile(
        string StoredName, string Title, string FileName, string ContentType,
        long Size, DateTime Mtime, IReadOnlyList<string> Chain);
}
