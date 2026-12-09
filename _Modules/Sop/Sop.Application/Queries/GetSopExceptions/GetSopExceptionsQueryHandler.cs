using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Queries.GetSopExceptions;

public sealed class GetSopExceptionsQueryHandler(ISopReader reader, ISopPageDirectory pages)
    : IQueryHandler<GetSopExceptionsQuery, IReadOnlyList<SopExceptionRow>>
{
    public async Task<IReadOnlyList<SopExceptionRow>> HandleAsync(GetSopExceptionsQuery query, CancellationToken ct = default)
    {
        var heldBack = (await reader.GetMigrationMembersAsync(ct))
            .Where(m => m.Outcome == MigrationOutcome.HeldBack).Select(m => m.SopId).ToHashSet();
        var sops = (await reader.GetAllAsync(ct))
            .Where(s => s.Origin == SopOrigin.WordImport && s.State is not (SopState.Retired or SopState.NotSop))
            .Where(s => s.Exception != SourceProblem.None || heldBack.Contains(s.SopId))
            .ToList();
        var facts = await pages.GetFactsAsync(sops.Select(s => s.PageId).ToList(), ct);

        return sops.Select(s =>
            {
                var f = facts.GetValueOrDefault(s.PageId);
                var phase = s.State == SopState.Official ? ExceptionPhase.AfterPublish
                    : heldBack.Contains(s.SopId) ? ExceptionPhase.HeldBack : ExceptionPhase.BeforePublish;
                var action = phase switch
                {
                    ExceptionPhase.AfterPublish when s.Exception == SourceProblem.Changed => ExceptionAction.IncorporateOrDecline,
                    ExceptionPhase.HeldBack => ExceptionAction.Review,
                    _ => ExceptionAction.None,
                };
                var reason = s.Exception != SourceProblem.None
                    ? (phase == ExceptionPhase.AfterPublish && s.Exception == SourceProblem.Changed
                        ? "The Word file changed after the SOP went live. Incorporate the change into the page, or decline it."
                        : SopMessages.Problem(s.Exception))
                    : "Held back at go-live: review it, then publish it on its own.";
                return new SopExceptionRow(s.SopId, s.PageId, f?.Title ?? "(page missing)", f?.SectionPath ?? "",
                    s.SourceRelativePath, s.SourceCatalogId, s.State, s.Exception, reason, s.ExceptionAt, phase, action);
            })
            .OrderBy(r => r.Phase).ThenBy(r => r.Section, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
