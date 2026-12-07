using Core.Application.Messaging;
using Sop.Application.Abstractions;
using Sop.Domain;

namespace Sop.Application.Commands.RecheckWordSource;

public sealed class RecheckWordSourceCommandHandler(ISopUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<RecheckWordSourceCommand, WordSourceRecheck>
{
    public const string FlaggedBy = "Word import";

    public async Task<WordSourceRecheck> HandleAsync(RecheckWordSourceCommand command, CancellationToken ct = default)
    {
        await using var scope = await uow.BeginAsync(ct);
        var sop = await scope.Sops.GetByIdAsync(command.SopId, ct)
                  ?? throw new InvalidOperationException("That SOP no longer exists.");
        if (sop.State == SopState.Retired) return WordSourceRecheck.Retired;
        if (string.Equals(sop.SourceHash, command.Sha256, StringComparison.OrdinalIgnoreCase)) return WordSourceRecheck.Unchanged;

        // Never overwrite the page. Record the reason once (the first time it was seen).
        var now = clock.GetUtcNow().UtcDateTime;
        var result = sop.IsWorkingCopy ? WordSourceRecheck.ChangedFlaggedForReview : WordSourceRecheck.ChangedOfficialKept;
        if (sop.State == SopState.Imported) sop.Flag(now, FlaggedBy);
        if (sop.Exception != SourceProblem.Changed) sop.RecordSourceProblem(SourceProblem.Changed, now);
        await scope.Sops.UpdateAsync(sop, ct);
        await scope.CommitAsync(ct);
        return result;
    }
}
