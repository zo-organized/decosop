using Sop.Domain;

namespace Sop.Application.Queries.GetSopExceptions;

/// <summary>
/// The exceptions list (§6.6, Appendix A 4.11): SOPs whose Word original could not be confirmed,
/// SOPs held back at go-live, and Official SOPs whose Word file changed after publish. Reading it
/// changes nothing: no check is run and no exception is cleared.
/// </summary>
public sealed record GetSopExceptionsQuery;

public enum ExceptionPhase
{
    /// <summary>Before publish: the Word file is still official.</summary>
    BeforePublish,

    /// <summary>Named at go-live as held back: the Word file stays official until it is published on its own.</summary>
    HeldBack,

    /// <summary>After publish: the Binder page is official; the Word file needs a decision or could not be checked for archiving.</summary>
    AfterPublish,
}

public enum ExceptionAction { None, Review, IncorporateOrDecline }

public sealed record SopExceptionRow(
    int SopId, int PageId, string Title, string Section, string? SourceRelativePath, int? SourceCatalogId,
    SopState State, SourceProblem Problem, string Reason, DateTime? Since, ExceptionPhase Phase, ExceptionAction Action)
{
    /// <summary>Which copy staff read now.</summary>
    public string OfficialCopy => State == SopState.Official ? "Binder page" : "Word file";
}
