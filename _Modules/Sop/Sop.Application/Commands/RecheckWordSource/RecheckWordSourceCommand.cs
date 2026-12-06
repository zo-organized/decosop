namespace Sop.Application.Commands.RecheckWordSource;

/// <summary>
/// The importer met a Word file that already has an SOP record. Nothing is ever overwritten:
/// an unchanged file is simply skipped; a changed one is marked so a person decides (spec §6.6).
/// <see cref="Sha256"/> is the hash of the file's current bytes.
/// </summary>
public sealed record RecheckWordSourceCommand(int SopId, string Sha256);

public enum WordSourceRecheck
{
    /// <summary>Same content as imported; nothing to do.</summary>
    Unchanged,

    /// <summary>Changed before acceptance: flagged, with the reason, in Review imports.</summary>
    ChangedFlaggedForReview,

    /// <summary>Changed after acceptance: the Binder page stays official; the reason is recorded.</summary>
    ChangedOfficialKept,

    /// <summary>The SOP is retired; the file is ignored.</summary>
    Retired,
}
