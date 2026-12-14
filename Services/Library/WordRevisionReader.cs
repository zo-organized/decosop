using Sop.Domain;

namespace DecoSOP.Services.Library;

/// <summary>One Word revision, or why it cannot be had: <c>Bytes</c> is set only when Ready.</summary>
public sealed record VerifiedWordRevision(RevisionPreviewStatus Status, string FileName = "", string Sha256 = "", byte[]? Bytes = null);

/// <summary>
/// Reads a Word original once and hands it out only if it is the revision asked for. Callers use
/// these bytes and never the file again, which may be saved at any moment.
/// </summary>
public sealed class WordRevisionReader(CatalogSourceFiles files)
{
    /// <summary>A fingerprint that is not one at all matches no file, so it too is "look again".</summary>
    public async Task<VerifiedWordRevision> ReadAsync(int catalogId, string wordHash, CancellationToken ct = default)
    {
        var (source, bytes, fileName) = await files.ReadAsync(catalogId, ct);
        if (bytes is null) return new(RevisionPreviewStatus.Unavailable);
        return SopRecord.SameHash(source.Sha256, wordHash)
            ? new(RevisionPreviewStatus.Ready, fileName, source.Sha256!, bytes)
            : new(RevisionPreviewStatus.ChangedAgain);
    }
}
