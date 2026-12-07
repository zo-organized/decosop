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
    Official,
    Retired,
}

public static class SopStandings
{
    /// <summary>An unaccepted import: its working copy opens only from Review imports.</summary>
    public static bool IsAwaitingReview(this SopStanding s) => s is SopStanding.Imported or SopStanding.Flagged;
}
