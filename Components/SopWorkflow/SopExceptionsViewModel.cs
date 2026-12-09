using Core.Application.Messaging;
using Sop.Application.Queries.GetSopExceptions;

namespace DecoSOP.Components.SopWorkflow;

/// <summary>The exceptions list (Appendix A 4.11), grouped by phase. Reading it changes nothing.</summary>
public sealed class SopExceptionsViewModel(IQueryHandler<GetSopExceptionsQuery, IReadOnlyList<SopExceptionRow>> query)
{
    public IReadOnlyList<SopExceptionRow>? Rows { get; private set; }

    public async Task LoadAsync() => Rows = await query.HandleAsync(new GetSopExceptionsQuery());

    public IEnumerable<IGrouping<ExceptionPhase, SopExceptionRow>> Groups
        => (Rows ?? []).GroupBy(r => r.Phase).OrderBy(g => g.Key);

    public static string PhaseLabel(ExceptionPhase p) => p switch
    {
        ExceptionPhase.BeforePublish => "Before go-live",
        ExceptionPhase.HeldBack => "Held back at go-live",
        _ => "After go-live",
    };

    /// <summary>Where the row's action is done.</summary>
    public static string? ActionHref(SopExceptionRow r) => r.Action switch
    {
        ExceptionAction.IncorporateOrDecline => $"/sop-exceptions/{r.SopId}/word-change",
        ExceptionAction.Review => "/review-imports",
        _ => null,
    };

    public static string ActionLabel(SopExceptionRow r) => r.Action switch
    {
        ExceptionAction.IncorporateOrDecline => "Incorporate or decline",
        ExceptionAction.Review => "Review and publish",
        _ => "",
    };
}
