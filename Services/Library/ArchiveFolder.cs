using Sop.Application.Abstractions;

namespace DecoSOP.Services.Library;

/// <summary>
/// What the server can see of archive moves (§8.4): whether a Word original is still in the synced
/// SOP folder, and the hash of a file in the archive folder when one is configured
/// (<c>Archive:Root</c>) and readable. Only reads: it never moves, copies or deletes a file.
/// <c>Archive:PersonMayConfirm</c> (default false) allows a person to confirm a move the server
/// cannot check, and stays off until Jennifer approves that method (§10 item 5).
/// </summary>
public sealed class ArchiveFolder(Func<string> sopRoot, string? archiveRoot, bool personMayConfirm) : IArchiveLocations
{
    public ArchiveFolder(IConfiguration config)
        : this(SopFileService.GetUploadDirectory, config["Archive:Root"], config.GetValue("Archive:PersonMayConfirm", false)) { }

    public bool PersonMayConfirm => personMayConfirm;

    public Task<bool> SourceStillPresentAsync(string sourceRelativePath, CancellationToken ct = default)
        => Task.FromResult(Inside(sopRoot(), sourceRelativePath) is { } full && File.Exists(full));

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
