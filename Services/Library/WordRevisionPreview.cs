using Sop.Application.Abstractions;

namespace DecoSOP.Services.Library;

public enum RevisionPreviewStatus
{
    Ready,

    /// <summary>The file is not the revision asked for any more: look again.</summary>
    ChangedAgain,

    /// <summary>The file is missing, or its folder cannot be read.</summary>
    Unavailable,

    /// <summary>The server cannot make a PDF of it.</summary>
    NotConverted,
}

/// <summary>
/// A PDF of one exact revision of a Word original, for the Word change screen (spec §6.6): the
/// reviewer decides on a fingerprint, so what they read must be the bytes with that fingerprint.
/// The ordinary file preview is kept per file name and can be older than the file; this one is made
/// from, and kept under, the fingerprint itself.
/// </summary>
public sealed class WordRevisionPreview(CatalogSourceFiles files, Func<string, string, Task<string?>> makePdf)
{
    public WordRevisionPreview(CatalogSourceFiles files) : this(files, PdfConversionService.GetOrCreatePdfAsync) { }

    /// <summary>Whether this server can show Word files as PDF at all (LibreOffice).</summary>
    public static bool IsSupported => PdfConversionService.IsLibreOfficeAvailable();

    public async Task<(RevisionPreviewStatus Status, string? PdfPath)> GetPdfAsync(int catalogId, string wordHash, CancellationToken ct = default)
    {
        var (source, bytes, fileName) = await files.ReadAsync(catalogId, ct);
        if (bytes is null) return (RevisionPreviewStatus.Unavailable, null);
        if (!global::Sop.Domain.SopRecord.SameHash(source.Sha256, wordHash)) return (RevisionPreviewStatus.ChangedAgain, null);

        // Convert a private copy of exactly these bytes: the original may be saved again meanwhile.
        var dir = Directory.CreateTempSubdirectory("decosop-revision-");
        try
        {
            var name = $"word-revision-{source.Sha256}{Path.GetExtension(fileName)}";
            var copy = Path.Combine(dir.FullName, name);
            await File.WriteAllBytesAsync(copy, bytes, ct);
            // The name is the content, so a PDF already made for it is never out of date.
            File.SetLastWriteTimeUtc(copy, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            // LibreOffice's first start on a server can fail while it sets itself up: try once more.
            var pdf = await makePdf(copy, name) ?? await makePdf(copy, name);
            return pdf is null ? (RevisionPreviewStatus.NotConverted, null) : (RevisionPreviewStatus.Ready, pdf);
        }
        finally
        {
            try { dir.Delete(recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
