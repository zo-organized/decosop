using System.Security.Cryptography;
using DecoSOP.Data;
using Microsoft.EntityFrameworkCore;
using Sop.Application.Abstractions;

namespace DecoSOP.Services.Library;

/// <summary>
/// The SOP file catalog (decosop.db, SopFiles) as the Sop module needs it: find a Word original
/// by its catalog ID and hash its content. Reading content can hydrate a OneDrive placeholder;
/// that is intended here, as acceptance must look at the real bytes.
/// </summary>
public sealed class CatalogSourceFiles(IDbContextFactory<AppDbContext> dbFactory, Func<string> sopRoot) : ISourceFileCatalog
{
    public CatalogSourceFiles(IDbContextFactory<AppDbContext> dbFactory) : this(dbFactory, SopFileService.GetUploadDirectory) { }

    public async Task<SourceFileHash> HashAsync(int catalogId, CancellationToken ct = default)
    {
        string? stored;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            stored = await db.SopFiles.AsNoTracking().Where(f => f.Id == catalogId).Select(f => f.StoredFileName).FirstOrDefaultAsync(ct);
        if (stored is null) return SourceFileHash.Missing;

        var path = Path.Combine(sopRoot(), stored);
        if (!File.Exists(path)) return SourceFileHash.Missing;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, useAsync: true);
            return new SourceFileHash(SourceFileStatus.Found, await SourceHash.OfAsync(stream, ct));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return File.Exists(path) ? SourceFileHash.Unreadable : SourceFileHash.Missing;
        }
    }
}

/// <summary>The one hash used for Word originals: SHA-256, lower-case hex.</summary>
public static class SourceHash
{
    public static string Of(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static async Task<string> OfAsync(Stream stream, CancellationToken ct = default)
        => Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
}
