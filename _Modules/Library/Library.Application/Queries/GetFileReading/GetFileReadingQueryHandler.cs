using Core.Application.Messaging;
using Library.Application.Abstractions;
using Library.Domain;

namespace Library.Application.Queries.GetFileReading;

/// <summary>
/// Reads the file, its SOP state and what the server has, and applies the Library's rules. Null
/// when the catalog has no such file, or the viewer doesn't show it (an Official SOP's Word original
/// opens its page; a retired SOP's opens the retired notice).
/// </summary>
public sealed class GetFileReadingQueryHandler(ILibraryCatalog catalog, ISopStandings sops, IFilePreviews previews)
    : IQueryHandler<GetFileReadingQuery, FileReading?>
{
    public async Task<FileReading?> HandleAsync(GetFileReadingQuery query, CancellationToken ct = default)
    {
        if (await catalog.GetFileAsync(query.Area, query.FileId, ct) is not { } f) return null;

        // Only the SOP area has SOP records (D11).
        var sop = query.Area == LibraryArea.Sops
            ? (await sops.ForSourceFilesAsync([f.FileId], ct)).GetValueOrDefault(f.FileId)
            : null;
        var file = new SyncedFile(f.FileId, f.Title, f.FileName, f.RelativePath, query.Area, f.Section,
            sop?.Standing ?? SopStanding.None, sop?.PageId);
        if (LibraryItemRules.Browse(file) is not { } item) return null;

        var plan = FilePreviews.Plan(file.Kind, await previews.SourceExistsAsync(query.Area, f.RelativePath, ct),
            previews.ConverterAvailable);
        return new FileReading(item, f.FileName, file.Kind, plan);
    }
}
