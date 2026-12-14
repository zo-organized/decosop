using System.Security.Cryptography;
using DecoSOP.Data;
using Microsoft.EntityFrameworkCore;
using Sop.Application.Abstractions;

namespace DecoSOP.Services.Library;

/// <summary>
/// The SOP file catalog (decosop.db, SopFiles) as the Sop module needs it: find a Word original
/// by its catalog ID and hash its content. Reading content can hydrate a OneDrive placeholder;
/// that is intended here, as acceptance must look at the real bytes. A file is Missing only when
/// its folder was listed and it is not there; an offline or inaccessible folder is Unreadable
/// (the same walk as <see cref="ArchiveFolder"/>).
/// </summary>
public sealed class CatalogSourceFiles(IDbContextFactory<AppDbContext> dbFactory, Func<string> sopRoot) : ISourceFileCatalog
{
    public CatalogSourceFiles(IDbContextFactory<AppDbContext> dbFactory) : this(dbFactory, () => SopFileService.SourceRoot) { }

    public async Task<SourceFileHash> HashAsync(int catalogId, CancellationToken ct = default)
    {
        var (presence, path) = await LocateAsync(catalogId, ct);
        if (path is null) return presence == SourcePresence.Absent ? SourceFileHash.Missing : SourceFileHash.Unreadable;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
            return new SourceFileHash(SourceFileStatus.Found, await SourceHash.OfAsync(stream, ct));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return SourceFileHash.Unreadable;
        }
    }

    /// <summary>
    /// The file's bytes, read once, with their hash: what is converted or shown is exactly what the
    /// hash names. <c>Bytes</c> is null when the file is missing or cannot be read (see the hash's status).
    /// </summary>
    public async Task<(SourceFileHash Hash, byte[]? Bytes, string FileName)> ReadAsync(int catalogId, CancellationToken ct = default)
    {
        var (presence, path) = await LocateAsync(catalogId, ct);
        if (path is null) return (presence == SourcePresence.Absent ? SourceFileHash.Missing : SourceFileHash.Unreadable, null, "");
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, ct);
            var bytes = copy.ToArray();
            return (new SourceFileHash(SourceFileStatus.Found, SourceHash.Of(bytes)), bytes, Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (SourceFileHash.Unreadable, null, "");
        }
    }

    private async Task<(SourcePresence Presence, string? FullPath)> LocateAsync(int catalogId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var stored = await db.SopFiles.AsNoTracking().Where(f => f.Id == catalogId).Select(f => f.StoredFileName).FirstOrDefaultAsync(ct);
        return stored is null ? (SourcePresence.Absent, null) : ArchiveFolder.Locate(sopRoot(), stored);
    }
}

/// <summary>The one hash used for Word originals: SHA-256, lower-case hex.</summary>
public static class SourceHash
{
    public static string Of(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static async Task<string> OfAsync(Stream stream, CancellationToken ct = default)
        => Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
}
