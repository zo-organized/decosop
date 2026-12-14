using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands;

/// <summary>
/// A changed Word file converted again into an unpublished SOP's existing page, inside the caller's
/// write scope: a new version of the same page (the earlier one stays in its history), the new
/// fingerprint, and any review cleared. Shared by the importer (before go-live) and the re-import
/// of a named holdback (after it). Does not commit.
/// </summary>
internal static class SopReconverting
{
    public static async Task<PageSaveOutcome> ReconvertAsync(ISopWriteScope scope, SopRecord sop, SopPage page, string html,
        string wordHash, DateTime now, string? by, CancellationToken ct)
    {
        var saved = await scope.Pages.SavePageAsync(page.PageId, page.SectionId, page.Title, html, page.Version, overwrite: false, by, ct);
        if (saved.Status != PageSaveStatus.Saved) return saved;
        sop.Reconverted(wordHash, now, by);
        await scope.Sops.UpdateAsync(sop, ct);
        return saved;
    }
}
