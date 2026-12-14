namespace Sop.Application.Commands.RecheckWordSource;

/// <summary>
/// The importer met a Word file that already has an SOP record (§6.7). <see cref="Sha256"/> is the
/// hash of the file's current bytes. Unchanged (same as the converted bytes): skipped, keeping the
/// working copy and its review. Changed before go-live: <see cref="ConvertedHtml"/> (the new
/// conversion of exactly those bytes) becomes a new version of the same working-copy page, and
/// the SOP needs another review. Changed after publish: never re-converted; the reason is recorded.
/// </summary>
public sealed record RecheckWordSourceCommand(int SopId, string Sha256, string? ConvertedHtml = null);

public enum WordSourceRecheck
{
    /// <summary>Same content as imported; nothing to do.</summary>
    Unchanged,

    /// <summary>Changed before publish, with no new conversion given: flagged, with the reason, in Review imports.</summary>
    ChangedFlaggedForReview,

    /// <summary>Changed before publish: converted again into a new page version; review cleared; flagged.</summary>
    ChangedConvertedAgain,

    /// <summary>The Word file was marked Not an SOP; it is never imported again.</summary>
    NotAnSop,

    /// <summary>Changed after publish: the Binder page stays official; the reason is recorded.</summary>
    ChangedOfficialKept,

    /// <summary>The SOP is retired; the file is ignored.</summary>
    Retired,
}
