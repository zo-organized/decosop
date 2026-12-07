namespace Sop.Domain;

/// <summary>Where an SOP is in its life (spec §6.1).</summary>
public enum SopState
{
    /// <summary>Imported from Word, waiting in Review imports. The Word original is official.</summary>
    Imported,

    /// <summary>Imported, but the conversion needs fixing. Editable only inside Review imports.</summary>
    Flagged,

    /// <summary>The Binder page is the official SOP; every save is official (D5).</summary>
    Official,

    /// <summary>No longer in use. The page is hidden; its official versions are kept.</summary>
    Retired,
}

/// <summary>How the SOP came to exist.</summary>
public enum SopOrigin
{
    /// <summary>Imported from a Word original under the SOP root.</summary>
    WordImport,

    /// <summary>Written directly in the Binder ("New in Binder" on the report).</summary>
    BinderOnly,

    /// <summary>
    /// A page that was already in the SOP area before the Sop module existed (trial data). It has
    /// no history to stand on, so it is never official: it can be read and retired, nothing else.
    /// </summary>
    PrePilot,
}

/// <summary>Why the Word original could not be confirmed at acceptance (spec §6.6).</summary>
public enum SourceProblem
{
    None,

    /// <summary>The file's content hash no longer matches the one taken at import.</summary>
    Changed,

    /// <summary>The file is no longer in the catalog or no longer on disk.</summary>
    Missing,

    /// <summary>The file is there but could not be read.</summary>
    Unreadable,

    /// <summary>The file was never matched to a catalog entry, so readers could not be redirected.</summary>
    NotInCatalog,
}

/// <summary>Why an official version was recorded.</summary>
public enum OfficialVersionReason
{
    /// <summary>Version 1 of a Binder-only SOP.</summary>
    Created,

    /// <summary>An imported SOP was accepted.</summary>
    Accepted,

    /// <summary>An official page was saved.</summary>
    Edited,

    /// <summary>An earlier page version was put back.</summary>
    Restored,
}
