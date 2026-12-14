using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands;

/// <summary>
/// Publishing one reviewed SOP inside the caller's write scope (§6.1): the review must still hold
/// (the Word file has the reviewed fingerprint and the page is at the reviewed version), and
/// official version 1 is the page's content at exactly that version. Nothing is converted or
/// imported again. Shared by the go-live Publish and the single held-back publish.
/// </summary>
internal static class SopPublishing
{
    /// <summary>Why this SOP cannot be published now, or null when it can.</summary>
    public static string? Problem(SopRecord sop, SopPage? page, SourceObservation seen)
    {
        if (sop.State != SopState.Reviewed) return sop.State switch
        {
            SopState.Flagged => "Flagged: it needs to be fixed and reviewed again.",
            SopState.Imported => "Not reviewed yet.",
            _ => $"It is {sop.State}.",
        };
        if (page is null) return "Its page no longer exists.";
        if (!seen.Readable) return SopMessages.Problem(seen.Problem);
        if (!SopRecord.SameHash(seen.Hash, sop.ReviewedHash)) return "The Word original changed after the review.";
        if (page.Version != sop.ReviewedPageVersion) return "The page changed after the review.";
        return null;
    }

    /// <summary>Makes the SOP Official with official version 1 = the reviewed page content. Does not commit.</summary>
    public static async Task PublishAsync(ISopWriteScope scope, SopRecord sop, SopPage page, DateTime now, string? publishedBy, CancellationToken ct)
    {
        sop.Publish(now, publishedBy);
        await scope.Sops.UpdateAsync(sop, ct);
        var number = await scope.Sops.NextOfficialNumberAsync(sop.SopId, ct);
        var version = OfficialVersion.Record(sop, number, page.Version, page.Title, page.Html,
            now, page.SavedBy, publishedBy, OfficialVersionReason.Accepted);
        await scope.Sops.AddOfficialVersionAsync(version, ct);
        sop.PointToOfficialVersion(version);
        await scope.Sops.UpdateAsync(sop, ct);
    }
}
