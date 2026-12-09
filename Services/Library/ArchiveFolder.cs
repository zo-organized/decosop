using Sop.Application.Abstractions;

namespace DecoSOP.Services.Library;

/// <summary>
/// What the server can see of archive moves (§8.4): whether a Word original is still in the synced
/// SOP folder, and the hash of a file in the archive folder (<c>Archive:Root</c>) when it is
/// configured and readable. Only reads: it never moves, copies or deletes a file. A folder that
/// cannot be read is reported as unreadable, never as "the file is gone".
/// </summary>
public sealed class ArchiveFolder(Func<string> sopRoot, string? archiveRoot) : IArchiveLocations
{
    public ArchiveFolder(IConfiguration config) : this(SopFileService.GetUploadDirectory, config["Archive:Root"]) { }

    public Task<SourcePresence> SourcePresenceAsync(string sourceRelativePath, CancellationToken ct = default)
        => Task.FromResult(Presence(sopRoot(), sourceRelativePath));

    /// <summary>
    /// Absent only when the SOP root (and, if it still exists, the file's own folder) could be
    /// listed and the file is not in it; any doubt is Unreadable.
    /// </summary>
    internal static SourcePresence Presence(string root, string relativePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return SourcePresence.Unreadable;
            if (Inside(root, relativePath) is not { } full) return SourcePresence.Unreadable;
            using (var entries = Directory.EnumerateFileSystemEntries(root).GetEnumerator()) entries.MoveNext();   // the root itself can be read
            if (File.Exists(full)) return SourcePresence.Present;
            var folder = Path.GetDirectoryName(full)!;
            if (Directory.Exists(folder))
            {
                var name = Path.GetFileName(full);
                return Directory.EnumerateFiles(folder).Any(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase))
                    ? SourcePresence.Present : SourcePresence.Absent;
            }
            return SourcePresence.Absent;   // its whole folder is gone from a readable root
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return SourcePresence.Unreadable;
        }
    }

    public async Task<SourceFileHash?> HashInArchiveAsync(string archivedRelativePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(archiveRoot) || !Directory.Exists(archiveRoot)) return null;
        var full = Inside(archiveRoot, archivedRelativePath)
                   ?? throw new ArgumentException("That place is outside the archive folder.", nameof(archivedRelativePath));
        if (!File.Exists(full)) return SourceFileHash.Missing;
        try
        {
            await using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
            return new SourceFileHash(SourceFileStatus.Found, await SourceHash.OfAsync(stream, ct));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return SourceFileHash.Unreadable;
        }
    }

    /// <summary>The full path of a relative path under <paramref name="root"/>, or null when it would leave the root.</summary>
    internal static string? Inside(string root, string relativePath)
    {
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(rootFull, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}
