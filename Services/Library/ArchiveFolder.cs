using Sop.Application.Abstractions;

namespace DecoSOP.Services.Library;

/// <summary>
/// What the server can see of archive moves (§8.4): whether a Word original is still in the synced
/// SOP folder, and the hash of a file in the archive folder (<c>Archive:Root</c>) when it is
/// configured and readable. Only reads: it never moves, copies or deletes a file.
/// <para>
/// Uncertain access is never taken as "gone". A file is Absent only when the walk from the root
/// reached a folder that could be listed in full and the next name is not in it; a root that is not
/// there, a folder that cannot be listed (access denied, offline, failed I/O) or a path that leaves
/// the root is Unreadable. A false <see cref="File.Exists(string)"/> or
/// <see cref="Directory.Exists(string)"/> is never used as proof: both are also false on access denied.
/// </para>
/// </summary>
public sealed class ArchiveFolder(Func<string> sopRoot, string? archiveRoot) : IArchiveLocations
{
    /// <summary>
    /// As the app registers it: the configured synced SOP folder itself, never a stand-in. When it is
    /// offline, or none is configured, every original is Unreadable and its entry stays pending.
    /// </summary>
    public ArchiveFolder(IConfiguration config) : this(() => SopFileService.SyncRoot ?? "", config["Archive:Root"]) { }

    public Task<SourcePresence> SourcePresenceAsync(string sourceRelativePath, CancellationToken ct = default)
        => Task.FromResult(Presence(sopRoot(), sourceRelativePath));

    /// <summary>Whether the file at <paramref name="relativePath"/> under <paramref name="root"/> is there, established by walking the path.</summary>
    internal static SourcePresence Presence(string root, string relativePath) => Locate(root, relativePath).Presence;

    /// <summary>
    /// Walks from <paramref name="root"/> through each folder of <paramref name="relativePath"/>,
    /// listing every folder on the way. Returns the full path when the file is found.
    /// </summary>
    internal static (SourcePresence Presence, string? FullPath) Locate(string root, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(relativePath)) return (SourcePresence.Unreadable, null);
        if (Inside(root, relativePath) is null) return (SourcePresence.Unreadable, null);
        var names = relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0 || names.Any(n => n is "." or "..")) return (SourcePresence.Unreadable, null);

        try
        {
            var current = new DirectoryInfo(Path.GetFullPath(root));
            for (var i = 0; i < names.Length; i++)
            {
                // List the whole folder first: an exception here means it cannot be read, so nothing below it is known.
                var entries = current.EnumerateFileSystemInfos("*", Listing).ToList();
                var match = entries.FirstOrDefault(e => string.Equals(e.Name, names[i], StringComparison.OrdinalIgnoreCase));
                if (i == names.Length - 1)
                    return match switch
                    {
                        null => (SourcePresence.Absent, null),
                        FileInfo file => (SourcePresence.Present, file.FullName),
                        _ => (SourcePresence.Present, null),   // something else holds the name: not proven gone
                    };
                if (match is null) return (SourcePresence.Absent, null);   // a readable folder without the next folder
                if (match is not DirectoryInfo next) return (SourcePresence.Absent, null);   // a file where a folder was
                current = next;
            }
            return (SourcePresence.Unreadable, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (SourcePresence.Unreadable, null);
        }
    }

    /// <summary>One folder, in full: hidden and system entries included, and no error swallowed.</summary>
    private static readonly EnumerationOptions Listing = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Simple,
    };

    public async Task<SourceFileHash?> HashInArchiveAsync(string archivedRelativePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(archiveRoot)) return null;
        if (Inside(archiveRoot, archivedRelativePath) is null)
            throw new ArgumentException("That place is outside the archive folder.", nameof(archivedRelativePath));
        var (presence, full) = Locate(archiveRoot, archivedRelativePath);
        if (presence == SourcePresence.Absent) return SourceFileHash.Missing;
        if (full is null) return SourceFileHash.Unreadable;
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
