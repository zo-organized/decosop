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

    /// <summary>The Word original could not be confirmed; the SOP stays unofficial (on the exceptions list).</summary>
    SourceCheckFailed,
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

    public static string Problem(SourceProblem problem) => problem switch
    {
        SourceProblem.Changed => "The Word original has changed since it was imported.",
        SourceProblem.Missing => "The Word original is missing.",
        SourceProblem.Unreadable => "The Word original could not be read.",
        SourceProblem.NotInCatalog => "The Word original is not in the file catalog, so readers could not be sent to the page.",
        _ => "",
    };
}
