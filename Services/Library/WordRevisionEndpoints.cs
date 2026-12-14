using DecoSOP.Components.Library;
using Library.Domain;

namespace DecoSOP.Services.Library;

/// <summary>
/// The exact Word revision the Word change screen asks a decision on (spec §6.6), as a PDF to read
/// there and as the Word file itself. Both name the fingerprint on the screen, so neither can show
/// other bytes. The ordinary address <c>/sops/{id}</c> still leads readers to the official page.
/// </summary>
public static class WordRevisionEndpoints
{
    public static void MapWordRevisions(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/sops/{id:int}/word-revision/{hash}",
            async (int id, string hash, WordRevisionPreview preview, RetiredSopCheck retired, CancellationToken ct) =>
            {
                if (await retired.IsRetiredFileAsync(LibraryArea.Sops, id, ct)) return Refused("This SOP is retired.", StatusCodes.Status410Gone);
                var (status, pdf) = await preview.GetPdfAsync(id, hash, ct);
                return status == RevisionPreviewStatus.Ready
                    ? Results.File(pdf!, "application/pdf", enableRangeProcessing: true)
                    : Refused(status);
            });

        app.MapGet("/api/sops/{id:int}/word-revision/{hash}/download",
            async (int id, string hash, HttpContext http, WordRevisionReader reader, RetiredSopCheck retired, CancellationToken ct) =>
            {
                // Every click asks again: the file may have changed, or the SOP been retired, since.
                http.Response.Headers.CacheControl = "no-store";
                if (await retired.IsRetiredFileAsync(LibraryArea.Sops, id, ct)) return Refused("This SOP is retired.", StatusCodes.Status410Gone);
                var revision = await reader.ReadAsync(id, hash, ct);
                return revision.Bytes is { } bytes
                    ? Results.File(bytes, FileScanUtil.GetContentType(revision.FileName), revision.FileName)
                    : Refused(revision.Status);
            });
    }

    private static IResult Refused(RevisionPreviewStatus status) => status switch
    {
        RevisionPreviewStatus.ChangedAgain =>
            Refused("The Word file changed again. Reload the comparison page and compare it again.", StatusCodes.Status409Conflict),
        RevisionPreviewStatus.NotConverted =>
            Refused("The server could not show this Word file. Download it and open it in Word instead.", StatusCodes.Status500InternalServerError),
        _ => Refused("The Word file cannot be read right now. Try again later.", StatusCodes.Status404NotFound),
    };

    private static IResult Refused(string message, int status) => Results.Text(message, "text/plain", statusCode: status);
}
