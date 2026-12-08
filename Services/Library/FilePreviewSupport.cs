using Library.Application.Abstractions;
using Library.Domain;

namespace DecoSOP.Services.Library;

/// <summary>
/// The Library's preview port over the synced folders and today's LibreOffice conversion
/// (<see cref="PdfConversionService"/>, the same one the <c>/preview-pdf</c> address uses, so the
/// PDF made here is the one that address then serves from its cache).
/// </summary>
public sealed class FilePreviewSupport(ILogger<FilePreviewSupport> log) : IFilePreviews
{
    public Task<bool> SourceExistsAsync(LibraryArea area, string relativePath, CancellationToken ct = default)
        => Task.FromResult(File.Exists(PathOf(area, relativePath)));

    public bool ConverterAvailable => PdfConversionService.IsLibreOfficeAvailable();

    public async Task<bool> ConvertAsync(LibraryArea area, CatalogFile file, CancellationToken ct = default)
    {
        var pdf = await PdfConversionService.GetOrCreatePdfAsync(PathOf(area, file.RelativePath), file.RelativePath);
        if (pdf is null)
            log.LogWarning("No preview for {Area} file {FileId}: {Error}", area, file.FileId, PdfConversionService.LastError);
        return pdf is not null;
    }

    private static string PathOf(LibraryArea area, string relativePath)
        => Path.Combine(area == LibraryArea.Docs ? DocumentService.GetUploadDirectory() : SopFileService.GetUploadDirectory(),
            relativePath.Replace('/', Path.DirectorySeparatorChar));
}
