namespace Sop.Domain;

/// <summary>Where an SOP is in its life (spec §6.1).</summary>
public enum SopState
{
    /// <summary>Imported from Word, waiting in Review imports. The Word original is official.</summary>
    Imported,

    /// <summary>Imported, but the conversion needs fixing. Editable only inside Review imports.</summary>
    Flagged,

    /// <summary>
    /// A reviewer checked the working copy against its Word original (D17). Records the Word
    /// fingerprint and the page version checked. Nothing changes for staff: they still read Word.
    /// </summary>
    Reviewed,

    /// <summary>The Binder page is the official SOP; every save is official (D5).</summary>
    Official,

    /// <summary>No longer in use. The page is hidden; its official versions are kept.</summary>
    Retired,

    /// <summary>
    /// The Word file is a form, not an SOP (§6.7): its working copy is hidden and the file stays an
    /// ordinary Word file. Never published, never archived.
    /// </summary>
    NotSop,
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

/// <summary>What happened to an SOP of the migration at go-live (§6.1).</summary>
public enum MigrationOutcome
{
    /// <summary>Published by the go-live Publish.</summary>
    Published,

    /// <summary>Deliberately left out at the go/no-go: stays Word-official until published on its own.</summary>
    HeldBack,

    /// <summary>A held-back SOP that was later reviewed and published on its own.</summary>
    HeldBackPublished,
}

/// <summary>How a reviewer resolved an Official SOP's changed Word file (§6.6).</summary>
public enum SourceResolutionKind
{
    /// <summary>The Word change was brought into the page by hand (a new official version).</summary>
    Incorporated,

    /// <summary>The Word change was not taken; the reason is recorded.</summary>
    Declined,
}

/// <summary>Where one Word original of an archive batch stands (§8.4).</summary>
public enum ArchiveEntryStatus
{
    /// <summary>Prepared: on the batch's list, to be moved by hand.</summary>
    Pending,

    /// <summary>The move was confirmed: the SOP record has its archive location. Final.</summary>
    Verified,

    /// <summary>
    /// Replaced: the Word file changed after the batch was prepared and the change was reconciled
    /// (incorporated or declined), so this entry's expected fingerprint is stale. Kept as history
    /// with its original evidence; it can never be confirmed, and a new batch can list the SOP. Final.
    /// </summary>
    Superseded,
}

/// <summary>How a confirmed move was verified. Hash only (Jennifer's §10 item 5 decision): there is no manual override.</summary>
public enum ArchiveVerification
{
    /// <summary>The server read the file in the archive and its hash matched the reviewed or reconciled fingerprint.</summary>
    HashMatched,
}
