namespace Library.Domain;

/// <summary>
/// Where an SOP stands in its workflow, as stored on its SOP record (spec §6.1). <see cref="None"/>
/// means there is no SOP record: a pre-pilot Binder page, or a file that is not an SOP's source.
/// </summary>
public enum SopStanding
{
    None,
    Imported,
    Flagged,

    /// <summary>Reviewed before go-live (D17): staff still read the Word original.</summary>
    Reviewed,
    Official,
    Retired,

    /// <summary>The Word file is a form, not an SOP (§6.7): it is an ordinary Word file; its working copy is gone.</summary>
    NotSop,
}

public static class SopStandings
{
    /// <summary>
    /// Not yet published (Imported, Flagged or Reviewed): the Word original is official, and the
    /// working copy opens only from Review imports.
    /// </summary>
    public static bool IsAwaitingReview(this SopStanding s) => s is SopStanding.Imported or SopStanding.Flagged or SopStanding.Reviewed;
}
