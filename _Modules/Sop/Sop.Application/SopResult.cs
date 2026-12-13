using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application;

public enum SopOutcome
{
    Ok,
    NotFound,

    /// <summary>Someone else saved the page first; <see cref="SopResult.Page"/> is their version.</summary>
    Conflict,

    /// <summary>Not allowed in the SOP's current state; <see cref="SopResult.Message"/> says why.</summary>
    Refused,

    /// <summary>The Word original could not be confirmed; nothing changed except the exceptions list.</summary>
    SourceCheckFailed,

    /// <summary>The page or Word file changed since the screen showed it; nothing was changed. Refresh and look again.</summary>
    Stale,
}

/// <summary>Outcome of a Sop command, for the screen to show.</summary>
public sealed record SopResult(SopOutcome Outcome, string? Message = null, SopPage? Page = null,
    int? SopId = null, SourceProblem Problem = SourceProblem.None)
{
    public bool Succeeded => Outcome == SopOutcome.Ok;

    public static SopResult Ok(SopPage? page = null, int? sopId = null) => new(SopOutcome.Ok, null, page, sopId);
    public static SopResult NotFound(string message) => new(SopOutcome.NotFound, message);
    public static SopResult Refused(string message, int? sopId = null) => new(SopOutcome.Refused, message, SopId: sopId);
    public static SopResult Conflict(SopPage? current) => new(SopOutcome.Conflict, "Someone else saved this page first.", current);
    public static SopResult Stale(string message, int? sopId = null) => new(SopOutcome.Stale, message, SopId: sopId);
    public static SopResult SourceFailed(SourceProblem problem, int sopId)
        => new(SopOutcome.SourceCheckFailed, SopMessages.Problem(problem), SopId: sopId, Problem: problem);
}

/// <summary>User-facing wording for refusals, kept in one place so screens and tests agree.</summary>
public static class SopMessages
{
    public const string PrePilot =
        "This is a pre-pilot page, not an official SOP. It can be read or retired, but not edited.";
    public const string WaitingForReview =
        "This SOP has not been accepted yet. Its working copy can only be changed in Review imports.";
    public const string NotFlagged =
        "Only flagged imports can be edited, and only inside Review imports. Flag it there first.";
    public const string Retired = "This SOP is retired and can no longer be changed.";
    public const string NotSop = "This Word file was marked Not an SOP. It stays an ordinary Word file.";
    public const string MigrationClosed =
        "The migration is closed (go-live has happened). Only a named holdback can still be reviewed and published, one at a time.";
    public const string MigrationOpen = "This is only possible after go-live.";
    public const string PageChanged = "The page changed since this screen showed it. Refresh and look again.";
    public const string WordChangedSinceShown = "The Word file changed since this screen showed it. Refresh and look again.";
    public const string WordChangedSinceConversion =
        "The Word file is not the one this working copy was converted from. Run the importer to convert it again, then review it.";
    public const string HeldBackWordChanged =
        "The Word file changed since this working copy was converted from it. Re-import the Word file, then review it.";

    public static string Problem(SourceProblem problem) => problem switch
    {
        SourceProblem.Changed => "The Word original has changed since it was converted, reviewed or reconciled.",
        SourceProblem.Missing => "The Word original is missing.",
        SourceProblem.Unreadable => "The Word original could not be read.",
        SourceProblem.NotInCatalog => "The Word original is not in the file catalog, so readers could not be sent to the page.",
        _ => "",
    };
}
