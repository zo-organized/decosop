using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands;

/// <summary>The one save path shared by SaveSopPage and RestoreSopVersion.</summary>
internal static class SopPageSaving
{
    /// <summary>Null when the SOP may be saved; otherwise the refusal to return.</summary>
    public static SopResult? Refusal(SopRecord? sop) => sop switch
    {
        null => SopResult.Refused(SopMessages.PrePilot),
        { State: SopState.Imported } => SopResult.Refused(SopMessages.WaitingForReview, sop.SopId),
        { State: SopState.Retired } => SopResult.Refused(SopMessages.Retired, sop.SopId),
        { State: SopState.NotSop } => SopResult.Refused(SopMessages.NotSop, sop.SopId),
        _ => null,
    };

    /// <summary>
    /// Saves the page and, for an Official SOP whose content changed, records the official
    /// version and points the SOP at it, all in the caller's scope. Flagged and Reviewed working
    /// copies are saved without an official version; a Reviewed one goes back to Flagged, since its
    /// page is no longer the version reviewed (§6.1). Does not commit.
    /// </summary>
    public static async Task<SopResult> SaveAsync(ISopWriteScope scope, SopRecord sop, int pageId, int? sectionId,
        string title, string html, int expectedVersion, bool overwrite, string? savedBy,
        OfficialVersionReason reason, DateTime now, CancellationToken ct)
    {
        var outcome = await scope.Pages.SavePageAsync(pageId, sectionId, title, html, expectedVersion, overwrite, savedBy, ct);
        switch (outcome.Status)
        {
            case PageSaveStatus.Conflict: return SopResult.Conflict(outcome.Page);
            case PageSaveStatus.NotFound: return SopResult.NotFound("This page no longer exists.");
        }

        var page = outcome.Page!;
        if (sop.State == SopState.Reviewed)
        {
            sop.WorkingCopyEdited(now, savedBy);
            await scope.Sops.UpdateAsync(sop, ct);
        }
        if (sop.State == SopState.Official && outcome.ContentChanged)
        {
            var number = await scope.Sops.NextOfficialNumberAsync(sop.SopId, ct);
            var version = OfficialVersion.Record(sop, number, page.Version, page.Title, page.Html,
                now, savedBy, savedBy, reason);
            await scope.Sops.AddOfficialVersionAsync(version, ct);
            sop.PointToOfficialVersion(version);
            await scope.Sops.UpdateAsync(sop, ct);
        }
        return SopResult.Ok(page, sop.SopId);
    }
}
