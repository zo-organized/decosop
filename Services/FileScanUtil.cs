using Microsoft.AspNetCore.StaticFiles;

namespace DecoSOP.Services;

/// <summary>
/// Shared helpers for scanning a folder tree into category/file structure: recursive
/// enumeration (a 1:1 mirror — no folder or extension filtering), name/title derivation
/// (folder names are used verbatim), and content-type mapping. Used by the folder reconciler.
/// </summary>
public static class FileScanUtil
{
    private static readonly EnumerationOptions Recurse = new() { RecurseSubdirectories = true };

    /// <summary>
    /// Recursively enumerate every file under baseDir, returning each file's relative path
    /// (forward slashes) and absolute path, ordered by relative path. No folder or extension
    /// filtering — the index is a 1:1 mirror of the folder. Only ~$ Office lock files
    /// (transient, not real content) are skipped; inaccessible directories are ignored.
    /// </summary>
    public static IEnumerable<(string RelPath, string FullPath)> WalkFiles(string baseDir)
        => Directory.EnumerateFiles(baseDir, "*", Recurse)
            .Where(f => !Path.GetFileName(f).StartsWith("~$"))
            .Select(f => (RelPath: Path.GetRelativePath(baseDir, f).Replace('\\', '/'), FullPath: f))
            .OrderBy(t => t.RelPath, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Recursively enumerate subdirectories under baseDir, each as a list of name segments
    /// (the category chain) from the root. Folder names are used verbatim so categories
    /// match the real folders exactly.
    /// </summary>
    public static IEnumerable<IReadOnlyList<string>> WalkDirectoryChains(string baseDir)
        => Directory.EnumerateDirectories(baseDir, "*", Recurse)
            .Select(d => Path.GetRelativePath(baseDir, d).Replace('\\', '/'))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(IReadOnlyList<string> (p) => p.Split('/'));

    /// <summary>
    /// Folder-by-folder walk under baseDir that, unlike <see cref="WalkFiles"/>, reports which
    /// folders could NOT be read (relative path, forward slashes, "" = the root itself). The
    /// reconciler must not treat files under an unreadable folder as deleted. Hidden/system
    /// entries and ~$ lock files are skipped, matching <see cref="WalkFiles"/>.
    /// </summary>
    public static TreeScan ScanTree(string baseDir)
    {
        var files = new List<(string RelPath, string FullPath)>();
        var dirs = new List<string>();
        var failed = new List<string>();
        var opts = new EnumerationOptions { IgnoreInaccessible = false, RecurseSubdirectories = false };

        var pending = new Stack<string>();
        pending.Push(baseDir);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            var rel = dir == baseDir ? "" : Path.GetRelativePath(baseDir, dir).Replace('\\', '/');
            List<string> dirFiles, subDirs;
            try
            {
                dirFiles = Directory.EnumerateFiles(dir, "*", opts).ToList();
                subDirs = Directory.EnumerateDirectories(dir, "*", opts).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                failed.Add(rel);
                continue;
            }

            foreach (var f in dirFiles)
                if (!Path.GetFileName(f).StartsWith("~$"))
                    files.Add((Path.GetRelativePath(baseDir, f).Replace('\\', '/'), f));
            foreach (var d in subDirs)
            {
                // Don't follow junctions / symbolic links: one pointing back up the tree would loop
                // and import endless copies. LinkTarget is null for ordinary folders, including
                // OneDrive cloud placeholders (their reparse point is not a link).
                try { if (new DirectoryInfo(d).LinkTarget is not null) continue; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed.Add(Path.GetRelativePath(baseDir, d).Replace('\\', '/')); continue; }
                dirs.Add(Path.GetRelativePath(baseDir, d).Replace('\\', '/'));
                pending.Push(d);
            }
        }

        files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.RelPath, b.RelPath));
        return new TreeScan(files, dirs, failed);
    }

    public sealed record TreeScan(
        IReadOnlyList<(string RelPath, string FullPath)> Files,
        IReadOnlyList<string> Directories,
        IReadOnlyList<string> FailedDirectories);

    /// <summary>File title = the file name without its extension, verbatim (the extension shows as a badge).</summary>
    public static string CleanTitle(string filename) => Path.GetFileNameWithoutExtension(filename);

    /// <summary>The category-name chain for a file's relative path (folder names verbatim; excludes the filename).</summary>
    public static IReadOnlyList<string> CategoryChainForRelPath(string relPath)
    {
        var parts = relPath.Replace('\\', '/').Split('/');
        if (parts.Length <= 1)
            return ["General"];
        return parts[..^1].ToList();
    }

    private static readonly FileExtensionContentTypeProvider Mime = CreateMime();

    private static FileExtensionContentTypeProvider CreateMime()
    {
        var p = new FileExtensionContentTypeProvider();
        p.Mappings.TryAdd(".odt", "application/vnd.oasis.opendocument.text");
        p.Mappings.TryAdd(".ods", "application/vnd.oasis.opendocument.spreadsheet");
        return p;
    }

    public static string GetContentType(string filename)
        => Mime.TryGetContentType(filename, out var type) ? type : "application/octet-stream";
}
